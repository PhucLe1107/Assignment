using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Assignment.Models;
using Assignment.Models.Common;
using Assignment.Models.Data;
using Assignment.Localization;
using Assignment.Models.Entities;
using Microsoft.Extensions.Localization;

namespace Assignment.Controllers
{
    [Authorize(Roles = "Admin,GiaoVu")]
    public class GradeController : Controller
    {
        private readonly EnglishCenterDbContext _context;
        private readonly IStringLocalizer<SharedResource> _localizer;

        public GradeController(EnglishCenterDbContext context, IStringLocalizer<SharedResource> localizer)
        {
            _context = context;
            _localizer = localizer;
        }

        // GET: /Grade?search=...&classId=1&examType=GiuaKy&page=1
        [HttpGet]
        public async Task<IActionResult> Index(string? search, int? classId, string? examType, int? page)
        {
            ViewData["CurrentSearch"] = search;
            ViewData["CurrentClassId"] = classId;
            ViewData["CurrentExamType"] = examType;

            ViewBag.ClassList = new SelectList(
                await _context.Classes.OrderByDescending(c => c.ClassId).ToListAsync(),
                "ClassId",
                "ClassName",
                classId
            );

            var query = _context.Grades
                .Include(g => g.Enrollment!)
                    .ThenInclude(e => e.Student)
                .Include(g => g.Enrollment!)
                    .ThenInclude(e => e.Class)
                        .ThenInclude(c => c.Course)
                .AsNoTracking()
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(g => g.Enrollment!.Student.FullName.Contains(search)
                                      || g.Enrollment!.Student.StudentCode.Contains(search)
                                      || g.Enrollment!.Class.ClassCode.Contains(search));
            }

            if (classId.HasValue && classId.Value > 0)
            {
                query = query.Where(g => g.Enrollment!.ClassId == classId.Value);
            }

            if (!string.IsNullOrWhiteSpace(examType))
            {
                query = query.Where(g => g.ExamType == examType);
            }

            query = query.OrderByDescending(g => g.GradeId);

            int pageSize = 10;
            int currentPage = page ?? 1;
            var pagedGrades = await PagedList<Grade>.CreateAsync(query, currentPage, pageSize);

            return View(pagedGrades);
        }

        // GET: /Grade/EnterGrades?classId=1&examType=GiuaKy
        [HttpGet]
        public async Task<IActionResult> EnterGrades(int? classId, string? examType)
        {
            var classes = await _context.Classes.OrderByDescending(c => c.ClassId).ToListAsync();
            ViewBag.ClassId = new SelectList(classes, "ClassId", "ClassName", classId);

            var model = new GradeSheetViewModel
            {
                ExamType = string.IsNullOrWhiteSpace(examType) ? "GiuaKy" : examType
            };

            if (classId.HasValue && classId.Value > 0)
            {
                var targetClass = await _context.Classes
                    .Include(c => c.Course)
                    .Include(c => c.Enrollments)
                        .ThenInclude(e => e.Student)
                    .FirstOrDefaultAsync(c => c.ClassId == classId.Value);

                if (targetClass != null)
                {
                    model.ClassId = targetClass.ClassId;
                    model.ClassName = targetClass.ClassName;
                    model.ClassCode = targetClass.ClassCode;
                    model.CourseName = targetClass.Course?.CourseName ?? "";
                    model.CourseType = targetClass.Course?.CourseType ?? "General";

                    var activeEnrollments = targetClass.Enrollments
                        .Where(e => e.LearningStatus == "DangHoc")
                        .OrderBy(e => e.Student.FullName)
                        .ToList();

                    var existingGrades = await _context.Grades
                        .Where(g => g.Enrollment!.ClassId == targetClass.ClassId && g.ExamType == model.ExamType)
                        .ToDictionaryAsync(g => g.EnrollmentId);

                    foreach (var en in activeEnrollments)
                    {
                        if (existingGrades.TryGetValue(en.EnrollmentId, out var existing))
                        {
                            model.Students.Add(new GradeStudentItem
                            {
                                EnrollmentId = en.EnrollmentId,
                                GradeId = existing.GradeId,
                                StudentCode = en.Student.StudentCode,
                                FullName = en.Student.FullName,
                                ListeningScore = existing.ListeningScore,
                                ReadingScore = existing.ReadingScore,
                                WritingScore = existing.WritingScore,
                                SpeakingScore = existing.SpeakingScore,
                                OverallScore = existing.OverallScore,
                                TeacherFeedback = existing.TeacherFeedback
                            });
                        }
                        else
                        {
                            model.Students.Add(new GradeStudentItem
                            {
                                EnrollmentId = en.EnrollmentId,
                                GradeId = null,
                                StudentCode = en.Student.StudentCode,
                                FullName = en.Student.FullName
                            });
                        }
                    }
                }
            }

            return View(model);
        }

        // POST: /Grade/SaveGrades
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveGrades(GradeSheetViewModel model)
        {
            if (model.ClassId <= 0)
            {
                ModelState.AddModelError("ClassId", _localizer["Vui lòng chọn lớp học!"]);
            }

            var currentClass = await _context.Classes
                .Include(c => c.Course)
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.ClassId == model.ClassId);

            if (currentClass == null)
            {
                ModelState.AddModelError(nameof(model.ClassId), "Lớp học không tồn tại.");
            }
            else
            {
                model.CourseType = currentClass.Course?.CourseType ?? "General";
                for (var i = 0; i < model.Students.Count; i++)
                    ValidateStudentScores(model.Students[i], model.CourseType, i);
            }

            if (ModelState.IsValid && currentClass != null)
            {
                string courseType = currentClass.Course?.CourseType ?? "General";

                foreach (var item in model.Students)
                {
                    // Tính Overall theo từng hệ chứng chỉ
                    double? overall = CalculateOverall(courseType, item.ListeningScore, item.ReadingScore, item.WritingScore, item.SpeakingScore);
                    string safeFeedback = item.TeacherFeedback ?? "";

                    bool hasData = item.ListeningScore.HasValue || item.ReadingScore.HasValue ||
                                   item.WritingScore.HasValue || item.SpeakingScore.HasValue ||
                                   !string.IsNullOrWhiteSpace(item.TeacherFeedback);

                    if (item.GradeId.HasValue && item.GradeId.Value > 0)
                    {
                        var existing = await _context.Grades.FindAsync(item.GradeId.Value);
                        if (existing != null)
                        {
                            existing.ExamType = model.ExamType;
                            existing.ListeningScore = item.ListeningScore;
                            existing.ReadingScore = item.ReadingScore;
                            existing.WritingScore = item.WritingScore;
                            existing.SpeakingScore = item.SpeakingScore;
                            existing.OverallScore = overall;
                            existing.TeacherFeedback = safeFeedback;
                            _context.Grades.Update(existing);
                        }
                    }
                    else if (hasData)
                    {
                        var newGrade = new Grade
                        {
                            EnrollmentId = item.EnrollmentId,
                            ExamType = model.ExamType,
                            ListeningScore = item.ListeningScore,
                            ReadingScore = item.ReadingScore,
                            WritingScore = item.WritingScore,
                            SpeakingScore = item.SpeakingScore,
                            OverallScore = overall,
                            TeacherFeedback = safeFeedback
                        };
                        _context.Grades.Add(newGrade);
                    }
                }

                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = _localizer["Lưu sổ điểm kỳ [{0}] thành công!", _localizer[DisplayLabels.ExamType(model.ExamType)]].Value;
                return RedirectToAction(nameof(EnterGrades), new { classId = model.ClassId, examType = model.ExamType });
            }

            var classes = await _context.Classes.OrderByDescending(c => c.ClassId).ToListAsync();
            ViewBag.ClassId = new SelectList(classes, "ClassId", "ClassName", model.ClassId);
            return View("EnterGrades", model);
        }

        // GET: /Grade/Delete/5
        [HttpGet]
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null) return NotFound();

            var grade = await _context.Grades
                .Include(g => g.Enrollment!)
                    .ThenInclude(e => e.Student)
                .Include(g => g.Enrollment!)
                    .ThenInclude(e => e.Class)
                        .ThenInclude(c => c.Course)
                .FirstOrDefaultAsync(m => m.GradeId == id);

            if (grade == null) return NotFound();

            return View(grade);
        }

        // POST: /Grade/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var grade = await _context.Grades.FindAsync(id);
            if (grade != null)
            {
                _context.Grades.Remove(grade);
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = _localizer["Đã xóa bản ghi điểm thành công!"].Value;
            }
            return RedirectToAction(nameof(Index));
        }

        private void ValidateStudentScores(GradeStudentItem student, string courseType, int index)
        {
            Validate("ListeningScore", student.ListeningScore, courseType == "IELTS" ? 9 : (courseType == "TOEIC" ? 495 : 990), courseType == "IELTS" ? 0.5 : 1);
            Validate("ReadingScore", student.ReadingScore, courseType == "IELTS" ? 9 : (courseType == "TOEIC" ? 495 : 990), courseType == "IELTS" ? 0.5 : 1);
            Validate("WritingScore", student.WritingScore, courseType == "IELTS" ? 9 : (courseType == "TOEIC" ? 200 : 990), courseType == "IELTS" ? 0.5 : 1);
            Validate("SpeakingScore", student.SpeakingScore, courseType == "IELTS" ? 9 : (courseType == "TOEIC" ? 200 : 990), courseType == "IELTS" ? 0.5 : 1);

            if (courseType == "TOEIC")
            {
                bool hasL = student.ListeningScore.HasValue;
                bool hasR = student.ReadingScore.HasValue;
                bool hasW = student.WritingScore.HasValue;
                bool hasS = student.SpeakingScore.HasValue;

                if (hasW || hasS)
                {
                    const string toeic4SkillsMsg = "TOEIC 4 kỹ năng yêu cầu nhập đủ cả 4 điểm Nghe, Đọc, Viết, Nói.";
                    if (!hasL) ModelState.AddModelError($"Students[{index}].ListeningScore", toeic4SkillsMsg);
                    if (!hasR) ModelState.AddModelError($"Students[{index}].ReadingScore", toeic4SkillsMsg);
                    if (!hasW) ModelState.AddModelError($"Students[{index}].WritingScore", toeic4SkillsMsg);
                    if (!hasS) ModelState.AddModelError($"Students[{index}].SpeakingScore", toeic4SkillsMsg);
                }
                else if (hasL != hasR)
                {
                    const string toeic2SkillsMsg = "TOEIC 2 kỹ năng yêu cầu nhập đủ cả điểm Nghe và Đọc.";
                    if (!hasL) ModelState.AddModelError($"Students[{index}].ListeningScore", toeic2SkillsMsg);
                    if (!hasR) ModelState.AddModelError($"Students[{index}].ReadingScore", toeic2SkillsMsg);
                }
            }

            void Validate(string field, double? score, double max, double step)
            {
                if (!score.HasValue) return;
                if (score < 0 || score > max || Math.Abs(score.Value / step - Math.Round(score.Value / step)) > 0.000001)
                {
                    var message = courseType switch
                    {
                        "IELTS" => "Điểm IELTS phải từ 0 đến 9, theo nấc 0,5.",
                        "TOEIC" when field is "ListeningScore" or "ReadingScore" => "Điểm TOEIC Listening/Reading phải là số nguyên từ 0 đến 495.",
                        "TOEIC" => "Điểm TOEIC Speaking/Writing phải là số nguyên từ 0 đến 200.",
                        _ => "Điểm phải là số nguyên từ 0 đến 990."
                    };
                    ModelState.AddModelError($"Students[{index}].{field}", message);
                }
            }
        }

        private double? CalculateOverall(string courseType, double? l, double? r, double? w, double? s)
        {
            bool isIelts = courseType == "IELTS";
            bool isToeic = courseType == "TOEIC";

            // Tính TOEIC (L&R tổng 0-990)
            if (isToeic)
            {
                return (l.HasValue && r.HasValue) ? l.Value + r.Value : null;
            }

            // Tính IELTS hoặc điểm trung bình khác
            var scores = new List<double>();
            if (l.HasValue) scores.Add(l.Value);
            if (r.HasValue) scores.Add(r.Value);
            if (w.HasValue) scores.Add(w.Value);
            if (s.HasValue) scores.Add(s.Value);

            if (!scores.Any()) return null;

            double avg = scores.Average();

            if (isIelts)
            {
                double floor = Math.Floor(avg);
                double rem = avg - floor;
                if (rem < 0.25) return floor;
                if (rem < 0.75) return floor + 0.5;
                return floor + 1.0;
            }

            return Math.Round(avg, 1);
        }
    }
}
