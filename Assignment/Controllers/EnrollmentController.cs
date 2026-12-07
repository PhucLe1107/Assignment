using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Assignment.Models;
using Assignment.Models.Common;
using Assignment.Models.Data;
using Assignment.Models.Entities;
using Microsoft.Extensions.Localization;

namespace Assignment.Controllers
{
    [Authorize(Roles = "Admin,GiaoVu")]
    public class EnrollmentController : Controller
    {
        private readonly EnglishCenterDbContext _context;
        private readonly IStringLocalizer<SharedResource> _localizer;

        public EnrollmentController(EnglishCenterDbContext context, IStringLocalizer<SharedResource> localizer)
        {
            _context = context;
            _localizer = localizer;
        }

        // GET: /Enrollment?search=abc&classId=1&paymentStatus=ConNo&page=1
        [HttpGet]
        public async Task<IActionResult> Index(string? search, int? classId, string? paymentStatus, int? page)
        {
            ViewData["CurrentSearch"] = search;
            ViewData["CurrentClassId"] = classId;
            ViewData["CurrentPaymentStatus"] = paymentStatus;

            ViewBag.ClassList = new SelectList(
                await _context.Classes.OrderByDescending(c => c.ClassId).ToListAsync(),
                "ClassId",
                "ClassName",
                classId
            );

            var query = _context.Enrollments
                .Include(e => e.Student)
                .Include(e => e.Class)
                    .ThenInclude(c => c.Course)
                .AsNoTracking()
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(e => e.Student.FullName.Contains(search)
                                      || e.Student.StudentCode.Contains(search)
                                      || e.Class.ClassCode.Contains(search)
                                      || e.Class.ClassName.Contains(search));
            }

            if (classId.HasValue && classId.Value > 0)
            {
                query = query.Where(e => e.ClassId == classId.Value);
            }

            if (!string.IsNullOrWhiteSpace(paymentStatus))
            {
                query = query.Where(e => e.PaymentStatus == paymentStatus);
            }

            query = query.OrderByDescending(e => e.EnrollmentId);

            int pageSize = 5;
            int currentPage = page ?? 1;
            var pagedEnrollments = await PagedList<Enrollment>.CreateAsync(query, currentPage, pageSize);

            return View(pagedEnrollments);
        }

        // GET: /Enrollment/Details/5
        [HttpGet]
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null) return NotFound();

            var enrollment = await _context.Enrollments
                .Include(e => e.Student)
                .Include(e => e.Class)
                    .ThenInclude(c => c.Course)
                .Include(e => e.Attendances)
                .Include(e => e.Grades)
                .FirstOrDefaultAsync(m => m.EnrollmentId == id);

            if (enrollment == null) return NotFound();

            return View(enrollment);
        }

        // GET: /Enrollment/Create
        [HttpGet]
        public async Task<IActionResult> Create(int? classId, int? studentId)
        {
            await PopulateDropDowns(classId, studentId);

            decimal defaultFee = 0;
            if (classId.HasValue)
            {
                var cls = await _context.Classes
                    .Include(c => c.Course)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.ClassId == classId.Value);
                if (cls?.Course != null)
                {
                    defaultFee = cls.Course.BaseTuitionFee;
                }
            }

            var model = new BulkEnrollmentViewModel
            {
                ClassId = classId ?? 0,
                EnrollmentDate = DateTime.Today,
                Rows = new List<BulkEnrollmentRowViewModel>()
            };

            if (studentId.HasValue && studentId.Value > 0)
            {
                model.Rows.Add(new BulkEnrollmentRowViewModel
                {
                    StudentId = studentId.Value,
                    ActualFee = defaultFee,
                    PaidAmount = 0,
                    LearningStatus = "DangHoc"
                });
            }

            // Luôn có sẵn 1 dòng trống ở cuối để nhập thêm nhanh
            model.Rows.Add(new BulkEnrollmentRowViewModel
            {
                ActualFee = defaultFee,
                PaidAmount = 0,
                LearningStatus = "DangHoc"
            });

            return View(model);
        }

        // POST: /Enrollment/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(BulkEnrollmentViewModel model)
        {
            model.Rows ??= new List<BulkEnrollmentRowViewModel>();

            // Bỏ qua các dòng trống chưa chọn học viên (ví dụ dòng trống tự động thêm ở cuối bảng)
            var validRows = new List<(BulkEnrollmentRowViewModel Row, int Index)>();
            for (int i = 0; i < model.Rows.Count; i++)
            {
                var row = model.Rows[i];
                if (!row.StudentId.HasValue || row.StudentId.Value <= 0)
                {
                    var prefix = $"Rows[{i}].";
                    foreach (var key in ModelState.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
                    {
                        ModelState.Remove(key);
                    }
                    continue;
                }

                validRows.Add((row, i));
            }

            if (validRows.Count == 0)
            {
                ModelState.AddModelError("", _localizer["Vui lòng chọn ít nhất một học viên để ghi danh."]);
            }

            var targetClass = await _context.Classes
                .Include(c => c.Enrollments)
                .FirstOrDefaultAsync(c => c.ClassId == model.ClassId);

            if (targetClass == null)
            {
                ModelState.AddModelError(nameof(model.ClassId), _localizer["Vui lòng chọn lớp học hợp lệ."]);
            }

            // Kiểm tra trùng lặp học viên trong cùng lần gửi và học viên đã ghi danh từ trước
            var seenStudentIds = new HashSet<int>();
            var existingStudentIds = targetClass?.Enrollments?.Select(e => e.StudentId).ToHashSet() ?? new HashSet<int>();

            foreach (var item in validRows)
            {
                int sid = item.Row.StudentId!.Value;
                if (!seenStudentIds.Add(sid))
                {
                    ModelState.AddModelError($"Rows[{item.Index}].StudentId", _localizer["Học viên này bị trùng lặp trong danh sách đang chọn."]);
                }
                else if (existingStudentIds.Contains(sid))
                {
                    ModelState.AddModelError($"Rows[{item.Index}].StudentId", _localizer["Học viên này đã được ghi danh vào lớp học được chọn!"]);
                }
            }

            // Validate sĩ số tối đa của lớp học
            if (targetClass != null && validRows.Count > 0)
            {
                int currentCount = targetClass.Enrollments?.Count ?? 0;
                int remainingCapacity = Math.Max(0, targetClass.MaxCapacity - currentCount);
                if (currentCount + validRows.Count > targetClass.MaxCapacity)
                {
                    ModelState.AddModelError("", _localizer[
                        "Lớp học hiện có {0}/{1} học viên (còn trống {2} chỗ). Không thể ghi danh thêm {3} học viên vì sẽ vượt quá sĩ số tối đa!",
                        currentCount, targetClass.MaxCapacity, remainingCapacity, validRows.Count]);
                }
            }

            if (ModelState.IsValid && targetClass != null)
            {
                var enrollmentsToAdd = new List<Enrollment>(validRows.Count);
                foreach (var item in validRows)
                {
                    var row = item.Row;
                    var paymentStatus = (row.PaidAmount >= row.ActualFee && row.ActualFee > 0)
                        ? "DaNopDu"
                        : "ConNo";

                    enrollmentsToAdd.Add(new Enrollment
                    {
                        StudentId = row.StudentId!.Value,
                        ClassId = model.ClassId,
                        EnrollmentDate = model.EnrollmentDate,
                        ActualFee = row.ActualFee,
                        PaidAmount = row.PaidAmount,
                        PaymentStatus = paymentStatus,
                        LearningStatus = string.IsNullOrWhiteSpace(row.LearningStatus) ? "DangHoc" : row.LearningStatus
                    });
                }

                _context.Enrollments.AddRange(enrollmentsToAdd);
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = _localizer["Đã ghi danh thành công {0} học viên vào lớp!", enrollmentsToAdd.Count].Value;
                return RedirectToAction(nameof(Index));
            }

            if (model.Rows.Count == 0)
            {
                model.Rows.Add(new BulkEnrollmentRowViewModel());
            }

            await PopulateDropDowns(model.ClassId, null);
            return View(model);
        }

        // GET: /Enrollment/Edit/5
        [HttpGet]
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null) return NotFound();

            var enrollment = await _context.Enrollments
                .Include(e => e.Student)
                .Include(e => e.Class)
                .FirstOrDefaultAsync(e => e.EnrollmentId == id);

            if (enrollment == null) return NotFound();

            await PopulateDropDowns(enrollment.ClassId, enrollment.StudentId);
            return View(enrollment);
        }

        // POST: /Enrollment/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, Enrollment enrollment)
        {
            if (id != enrollment.EnrollmentId) return NotFound();

            // Kiểm tra nếu đổi sang lớp khác mà sinh viên đã tồn tại
            bool isDuplicate = await _context.Enrollments.AnyAsync(e =>
                e.EnrollmentId != id &&
                e.StudentId == enrollment.StudentId &&
                e.ClassId == enrollment.ClassId);

            if (isDuplicate)
            {
                ModelState.AddModelError("", _localizer["Học viên này đã tồn tại trong lớp đã chọn!"]);
            }

            // Tự động chuẩn hóa trạng thái học phí
            if (enrollment.PaidAmount >= enrollment.ActualFee && enrollment.ActualFee > 0)
            {
                enrollment.PaymentStatus = "DaNopDu";
            }
            else
            {
                enrollment.PaymentStatus = "ConNo";
            }

            ModelState.Remove(nameof(enrollment.Student));
            ModelState.Remove(nameof(enrollment.Class));
            ModelState.Remove(nameof(enrollment.Attendances));
            ModelState.Remove(nameof(enrollment.Grades));

            if (ModelState.IsValid)
            {
                try
                {
                    _context.Enrollments.Update(enrollment);
                    await _context.SaveChangesAsync();
                    TempData["SuccessMessage"] = _localizer["Cập nhật thông tin ghi danh thành công!"].Value;
                    return RedirectToAction(nameof(Index));
                }
                catch (DbUpdateConcurrencyException)
                {
                    if (!EnrollmentExists(enrollment.EnrollmentId)) return NotFound();
                    throw;
                }
            }

            await PopulateDropDowns(enrollment.ClassId, enrollment.StudentId);
            return View(enrollment);
        }

        // GET: /Enrollment/Delete/5
        [HttpGet]
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null) return NotFound();

            var enrollment = await _context.Enrollments
                .Include(e => e.Student)
                .Include(e => e.Class)
                    .ThenInclude(c => c.Course)
                .FirstOrDefaultAsync(m => m.EnrollmentId == id);

            if (enrollment == null) return NotFound();

            return View(enrollment);
        }

        // POST: /Enrollment/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var enrollment = await _context.Enrollments
                .Include(e => e.Attendances)
                .Include(e => e.Grades)
                .FirstOrDefaultAsync(e => e.EnrollmentId == id);

            if (enrollment != null)
            {
                if ((enrollment.Attendances != null && enrollment.Attendances.Any()) ||
                    (enrollment.Grades != null && enrollment.Grades.Any()))
                {
                    TempData["ErrorMessage"] = _localizer["Không thể hủy ghi danh vì học viên này đã có dữ liệu điểm danh hoặc bảng điểm!"].Value;
                    return RedirectToAction(nameof(Index));
                }

                _context.Enrollments.Remove(enrollment);
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = _localizer["Đã hủy ghi danh học viên khỏi lớp thành công!"].Value;
            }

            return RedirectToAction(nameof(Index));
        }

        // Lấy học phí gốc, sĩ số và danh sách học viên đã ghi danh của lớp học qua JSON
        [HttpGet("api/classes/{classId:int}/fee")]
        [Produces("application/json")]
        public async Task<IActionResult> GetClassDefaultFee(int classId)
        {
            if (classId <= 0)
            {
                return BadRequest(new { message = _localizer["Mã lớp học không hợp lệ."].Value });
            }

            var classInfo = await _context.Classes
                .AsNoTracking()
                .Where(c => c.ClassId == classId)
                .Select(c => new
                {
                    fee = c.Course != null ? (decimal?)c.Course.BaseTuitionFee : null,
                    maxCapacity = c.MaxCapacity,
                    currentCount = c.Enrollments.Count,
                    enrolledStudentIds = c.Enrollments.Select(e => e.StudentId).ToList()
                })
                .FirstOrDefaultAsync();

            if (classInfo == null || classInfo.fee == null)
            {
                return NotFound(new { message = _localizer["Không tìm thấy thông tin học phí cho lớp học này."].Value });
            }

            return Ok(new
            {
                fee = classInfo.fee.Value,
                maxCapacity = classInfo.maxCapacity,
                currentCount = classInfo.currentCount,
                remainingCapacity = Math.Max(0, classInfo.maxCapacity - classInfo.currentCount),
                enrolledStudentIds = classInfo.enrolledStudentIds
            });
        }

        private bool EnrollmentExists(int id)
        {
            return _context.Enrollments.Any(e => e.EnrollmentId == id);
        }

        private async Task PopulateDropDowns(object? selectedClass = null, object? selectedStudent = null)
        {
            var classes = await _context.Classes
                .Include(c => c.Course)
                .OrderByDescending(c => c.ClassId)
                .Select(c => new {
                    c.ClassId,
                    Display = c.ClassCode + " - " + c.ClassName + " (" + (c.Course != null ? c.Course.CourseName : "") + ")"
                })
                .ToListAsync();

            var students = await _context.Students
                .OrderBy(s => s.FullName)
                .Select(s => new {
                    s.StudentId,
                    Display = s.StudentCode + " - " + s.FullName + " (" + s.PhoneNumber + ")"
                })
                .ToListAsync();

            ViewBag.ClassId = new SelectList(classes, "ClassId", "Display", selectedClass);
            ViewBag.StudentId = new SelectList(students, "StudentId", "Display", selectedStudent);
        }
    }
}
