using System.Text.Json;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;

namespace Renaissance.Application.Services;

/// <summary>What an outreach computer keeps ready to upload to the cloud after the outreach.</summary>
public static class CloudQueue
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    /// <summary>Adds a patient who was registered on the computer itself. Saved together with the caller's own changes.</summary>
    public static async Task AddPatientAsync(IApplicationDbContext db, Patient patient, string deviceId, CancellationToken cancellationToken)
    {
        if (await db.FieldForwardOutboxes.FindAsync([patient.Id], cancellationToken) is not null)
        {
            return;
        }

        var capturedAt = patient.CreatedDate ?? DateTime.UtcNow;
        db.FieldForwardOutboxes.Add(new FieldForwardOutbox
        {
            ClientRecordId = patient.Id,
            RecordType = "Patient",
            DeviceId = deviceId,
            PayloadJson = JsonSerializer.Serialize(new FieldPendingPatientDto
            {
                ClientRecordId = patient.Id,
                CapturedBy = patient.CreatedBy?.Split('|')[0],
                CapturedAtUtc = capturedAt,
                CareProgramId = patient.CareProgramId,
                ClientNumber = patient.ClientNumber,
                // Joins the cloud's patient of this number if there is one; otherwise registers them under it.
                SamePatientNumber = patient.ClientNumber,
                FullName = patient.FullName,
                Age = patient.Age,
                AgeUnit = patient.AgeUnit,
                Sex = patient.Sex,
                MaritalStatus = patient.MaritalStatus,
                Tribe = patient.Tribe,
                Religion = patient.Religion,
                Occupation = patient.Occupation,
                Education = patient.Education,
                MonthlyIncome = patient.MonthlyIncome,
                Address = patient.Address,
                PhoneNumber = patient.PhoneNumber
            }, Json),
            ClientNumber = patient.ClientNumber,
            LanServerId = patient.Id,
            Status = FieldForwardStatuses.Pending,
            CapturedAtUtc = capturedAt,
            QueuedAtUtc = DateTime.UtcNow
        });
    }
}
