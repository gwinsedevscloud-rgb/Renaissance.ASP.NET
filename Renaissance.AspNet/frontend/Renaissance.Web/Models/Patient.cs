using System.ComponentModel.DataAnnotations;

namespace Renaissance.Web.Models;

public class Patient : AuditEntity
{
    public Guid Id { get; set; }

    [Display(Name = "Patient Number")]
    [MaxLength(50)]
    public string ClientNumber { get; set; } = string.Empty;

    public string? RegisteredByName { get; set; }

    [Required, Display(Name = "Full Name")]
    [MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    [Required]
    public int Age { get; set; }

    [Required, Display(Name = "Age Unit")]
    [MaxLength(20)]
    public string AgeUnit { get; set; } = "Years";

    [Required]
    [MaxLength(20)]
    public string Sex { get; set; } = string.Empty;

    [Display(Name = "Marital Status")]
    [MaxLength(50)]
    public string? MaritalStatus { get; set; }

    [MaxLength(100)]
    public string? Tribe { get; set; }

    [MaxLength(100)]
    public string? Religion { get; set; }

    [MaxLength(150)]
    public string? Occupation { get; set; }

    [MaxLength(100)]
    public string? Education { get; set; }

    /// <summary>Average monthly income in naira, for adults only.</summary>
    public decimal? MonthlyIncome { get; set; }

    [MaxLength(500)]
    public string? Address { get; set; }

    [Display(Name = "Phone Number")]
    [MaxLength(50)]
    public string? PhoneNumber { get; set; }

    public Guid? CareProgramId { get; set; }
    public string? CareProgramName { get; set; }
    public string? CareProgramType { get; set; }
    public string? OutreachCode { get; set; }
    public DateTime? OutreachRegisteredAt { get; set; }
    public List<PatientClinicalHistoryItem> ClinicalHistory { get; set; } = [];
}

public class PatientClinicalHistoryItem
{
    public string Module { get; set; } = string.Empty;
    public int Count { get; set; }
    public DateTime? LastDate { get; set; }
}
