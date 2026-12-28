using Renaissance.Application.Common;
using Renaissance.Web.Models;
using Renaissance.Web.Models.Enums;

namespace Renaissance.Web.ViewModels;

public class ClientDashboardViewModel
{
    public Patient Patient { get; set; } = null!;
    public List<Triage> Triages { get; set; } = [];
    public List<Consultation> Consultations { get; set; } = [];
    public List<PharmacyPrescription> Prescriptions { get; set; } = [];
    public List<Laboratory> Laboratories { get; set; } = [];
    public List<DentalConsultation> DentalConsultations { get; set; } = [];
    public List<Ancillary> Ancillaries { get; set; } = [];
    public List<Optometrist> Optometrists { get; set; } = [];
    public List<Ophthalmologist> Ophthalmologists { get; set; } = [];
    public List<ServiceRecord> ServiceRecords { get; set; } = [];
    public bool HasPendingPharmacy { get; set; }
}

public class ConsultationFormViewModel
{
    public Guid? Id { get; set; }

    /// <summary>The record's last change when it was opened, sent back so nobody else's change is overwritten.</summary>
    public DateTime? UpdatedDate { get; set; }
    public Guid PatientId { get; set; }
    public string? DiagnosesText { get; set; }
    public string? TreatmentsText { get; set; }
    public string? ServicesReferredText { get; set; }
    public bool Referred { get; set; }
    public bool ItnOrder { get; set; }
    public bool ItnDispense { get; set; }

    /// <summary>Medicines chosen from the drug list. Null for organizations that prescribe in the pharmacy.</summary>
    public List<PrescribedDrug>? Prescribed { get; set; }

    public List<PharmacyPrescription>? ToPrescriptions() => Prescribed?.Select(p => new PharmacyPrescription
    {
        Id = p.Id,
        PatientId = PatientId,
        DrugCategory = p.DrugCategory,
        DrugName = p.DrugName,
        Dosage = p.Dosage,
        Frequency = p.Frequency,
        Duration = p.Duration,
        QuantityPrescribed = p.Quantity
    }).ToList();
    public string? OthersDiagnosisText { get; set; }
    public string? OthersTreatmentText { get; set; }
}

public class DentalFormViewModel
{
    public Guid? Id { get; set; }

    /// <summary>The record's last change when it was opened, sent back so nobody else's change is overwritten.</summary>
    public DateTime? UpdatedDate { get; set; }
    public Guid PatientId { get; set; }
    public string? DiagnosesText { get; set; }
    public string? TreatmentsText { get; set; }
    public string? DispensedItemsText { get; set; }
    public string? ServicesReferredText { get; set; }
    public bool Referred { get; set; }
    public string? OthersDiagnosisText { get; set; }
    public string? OthersTreatmentText { get; set; }
}

public class AncillaryFormViewModel
{
    public Guid? Id { get; set; }

    /// <summary>The record's last change when it was opened, sent back so nobody else's change is overwritten.</summary>
    public DateTime? UpdatedDate { get; set; }
    public Guid PatientId { get; set; }
    public string? ServicesText { get; set; }
    public string? PregnancyStatus { get; set; }

    /// <summary>What was given out, as answers to ServiceForms.Ancillary. Asked at MedReach only.</summary>
    public Dictionary<string, string> Given { get; set; } = [];

    public static AncillaryFormViewModel From(Ancillary a)
    {
        var vm = new AncillaryFormViewModel
        {
            Id = a.Id, PatientId = a.PatientId, UpdatedDate = a.UpdatedDate,
            ServicesText = string.Join("\n", a.Services),
            PregnancyStatus = a.PregnancyStatus
        };
        Keep(ServiceForms.Condoms, a.CondomsDispensed?.ToString());
        Keep(ServiceForms.Dewormed, YesNo(a.DewormingGiven));
        Keep(ServiceForms.NetGiven, YesNo(a.NetDispensed));
        return vm;

        void Keep(string key, string? value)
        {
            if (value is not null)
            {
                vm.Given[key] = value;
            }
        }

        static string? YesNo(bool? value) => value is null ? null : value.Value ? ServiceForms.Yes : ServiceForms.No;
    }

    public Ancillary ToRecord(Guid id) => new()
    {
        Id = id, PatientId = PatientId, UpdatedDate = UpdatedDate,
        Services = Helpers.ListTextHelper.FromMultiline(ServicesText),
        PregnancyStatus = PregnancyStatus,
        CondomsDispensed = int.TryParse(Given.GetValueOrDefault(ServiceForms.Condoms), out var condoms) ? condoms : null,
        DewormingGiven = Answer(ServiceForms.Dewormed),
        NetDispensed = Answer(ServiceForms.NetGiven)
    };

    private bool? Answer(string key) => Given.GetValueOrDefault(key) switch
    {
        ServiceForms.Yes => true,
        ServiceForms.No => false,
        _ => null
    };
}

public class OphthalmologistFormViewModel
{
    public Guid? Id { get; set; }

    /// <summary>The record's last change when it was opened, sent back so nobody else's change is overwritten.</summary>
    public DateTime? UpdatedDate { get; set; }
    public Guid PatientId { get; set; }
    public bool Referred { get; set; }
    public string? DiagnosesText { get; set; }
    public string? TreatmentsText { get; set; }
    public string? SurgeriesText { get; set; }
    public string? OthersDiagnosisText { get; set; }
    public string? OthersTreatmentText { get; set; }
    public string? OtherSurgeryText { get; set; }
    public string? VisualAcuityRight { get; set; }
    public string? VisualAcuityLeft { get; set; }
    public bool GlassesDispensed { get; set; }
}

public class PharmacyDispenseItemViewModel
{
    public Guid Id { get; set; }
    public string? DrugCategory { get; set; }
    public string? DrugName { get; set; }
    public string? Dosage { get; set; }
    public string? Frequency { get; set; }
    public string? Duration { get; set; }
    public DispensationStatus Status { get; set; }
    public int? QuantityDispensed { get; set; }
    public string? DispensationNote { get; set; }
}

public class PharmacyDispenseViewModel
{
    public Guid PatientId { get; set; }
    public string ClientNumber { get; set; } = string.Empty;
    public List<PharmacyDispenseItemViewModel> Items { get; set; } = [];
}
