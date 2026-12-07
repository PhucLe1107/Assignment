using System.ComponentModel.DataAnnotations;

namespace Assignment.Models
{
    public class BulkEnrollmentViewModel
    {
        [Required(ErrorMessage = "Vui lòng chọn lớp học")]
        [Display(Name = "Lớp học")]
        public int ClassId { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Ngày đăng ký")]
        public DateTime EnrollmentDate { get; set; } = DateTime.Today;

        public List<BulkEnrollmentRowViewModel> Rows { get; set; } = new();
    }

    public class BulkEnrollmentRowViewModel
    {
        [Display(Name = "Học viên")]
        public int? StudentId { get; set; }

        [Range(0, 100000000, ErrorMessage = "Học phí phải từ 0 đến 100.000.000 VNĐ")]
        [Display(Name = "Học phí")]
        public decimal ActualFee { get; set; }

        [Range(0, 100000000, ErrorMessage = "Số tiền đã nộp phải từ 0 đến 100.000.000 VNĐ")]
        [Display(Name = "Đã nộp")]
        public decimal PaidAmount { get; set; } = 0;

        [StringLength(30)]
        [Display(Name = "Trạng thái học ban đầu")]
        public string LearningStatus { get; set; } = "DangHoc";
    }
}
