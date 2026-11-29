using System.ComponentModel.DataAnnotations;

namespace Assignment.Models
{
    public class GradeSheetViewModel
    {
        [Required(ErrorMessage = "Vui lòng chọn lớp học")]
        public int ClassId { get; set; }

        public string? ClassName { get; set; }
        public string? ClassCode { get; set; }
        public string? CourseName { get; set; }
        public string CourseType { get; set; } = "General";

        [Required(ErrorMessage = "Vui lòng chọn hoặc nhập kỳ kiểm tra")]
        [Display(Name = "Kỳ kiểm tra")]
        public string ExamType { get; set; } = "GiuaKy";

        public List<GradeStudentItem> Students { get; set; } = new();
    }

    public class GradeStudentItem
    {
        public int EnrollmentId { get; set; }
        public int? GradeId { get; set; }
        public string StudentCode { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;

        [Display(Name = "Điểm Nghe (Listening)")]
        public double? ListeningScore { get; set; }

        [Display(Name = "Điểm Đọc (Reading)")]
        public double? ReadingScore { get; set; }

        [Display(Name = "Điểm Viết (Writing)")]
        public double? WritingScore { get; set; }

        [Display(Name = "Điểm Nói (Speaking)")]
        public double? SpeakingScore { get; set; }

        public double? OverallScore { get; set; }

        public string? TeacherFeedback { get; set; }
    }
}
