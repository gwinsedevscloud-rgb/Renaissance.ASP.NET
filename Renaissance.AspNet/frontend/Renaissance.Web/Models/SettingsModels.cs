namespace Renaissance.Web.Models;

public class HospitalSettingsDto
{
    public string FacilityName { get; set; } = string.Empty;
    public string ClientNumberPrefix { get; set; } = string.Empty;
    public string TimeZoneId { get; set; } = "UTC";
    public DateTime? UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }
}

public class UpdateHospitalSettingsRequest
{
    public string FacilityName { get; set; } = string.Empty;
    public string ClientNumberPrefix { get; set; } = string.Empty;
    public string TimeZoneId { get; set; } = "UTC";
}

public class LanSettingsDto
{
    public string WebAccessUrl { get; set; } = string.Empty;
    public string ApiAccessUrl { get; set; } = string.Empty;
}

public class UpdateLanSettingsRequest
{
    public string WebAccessUrl { get; set; } = string.Empty;
    public string ApiAccessUrl { get; set; } = string.Empty;
}

public class LanAccessStatusDto
{
    public bool IsPasswordConfigured { get; set; }
}

public class LanAccessUnlockRequest
{
    public string Password { get; set; } = string.Empty;
}

public class LanAccessUnlockResponse
{
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
}

public class ChangeLanAccessPasswordRequest
{
    public string CurrentPassword { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
}

public class PublicHospitalSettingsDto
{
    public string FacilityName { get; set; } = string.Empty;
}

public class DeploymentInfoDto
{
    public List<string> LocalIpAddresses { get; set; } = [];
    public int ApiPort { get; set; }
    public int WebPort { get; set; }
    public int FieldPort { get; set; }
    public string BindAddress { get; set; } = string.Empty;
    public bool AllowLanAccess { get; set; }
    public bool LanReady { get; set; }
    public bool ApiListening { get; set; }
    public bool WebListening { get; set; }
    public bool FieldListening { get; set; }
    public bool LanServicesRunning { get; set; }
    public string SuggestedStaffUrl { get; set; } = string.Empty;
    public string SuggestedApiUrl { get; set; } = string.Empty;
    public string SuggestedFieldUrl { get; set; } = string.Empty;
    public string StaffAccessUrl { get; set; } = string.Empty;
    public List<string> SetupSteps { get; set; } = [];
}

public class LanServerLaunchInfoDto
{
    public bool CanManageLanLauncher { get; set; }
    public bool DesktopShortcutExists { get; set; }
    public string? ProjectRoot { get; set; }
    public string? StartCommand { get; set; }
    public string? ShortcutPath { get; set; }
    public bool EnableCloudUpload { get; set; }
    public bool LanReady { get; set; }
}

public class LanServerLaunchResultDto
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? ShortcutPath { get; set; }
}

public class FieldDeviceDto
{
    public string DeviceId { get; set; } = string.Empty;
    public string? DeviceLabel { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime? FirstSeenUtc { get; set; }
    public DateTime? LastSeenUtc { get; set; }
    public DateTime? LastPullUtc { get; set; }
    public DateTime? LastPushUtc { get; set; }
    public int ReceiptCount { get; set; }
    public string? LastActor { get; set; }
    public DateTime? AuthorizedAtUtc { get; set; }
    public string? AuthorizedBy { get; set; }
    public DateTime? BlockedAtUtc { get; set; }
    public string? BlockedBy { get; set; }
}

public class FieldForwardStatusDto
{
    public bool Enabled { get; set; }
    public string DefaultCloudApiBaseUrl { get; set; } = string.Empty;
    public int PendingCount { get; set; }
    public int FailedCount { get; set; }
    public int UploadedCount { get; set; }
    public DateTime? OldestPendingUtc { get; set; }
    public DateTime? LastUploadedUtc { get; set; }
    public List<FieldForwardItemDto> RecentFailures { get; set; } = [];
    public CloudConnectionDto? Connection { get; set; }
}

public class CloudConnectionDto
{
    public string Label { get; set; } = string.Empty;
    public string ConnectedBy { get; set; } = string.Empty;
    public DateTime ConnectedAtUtc { get; set; }
    public bool Online { get; set; }
    public DateTime? LastSentUtc { get; set; }
    public DateTime? LastDownloadUtc { get; set; }
    public string? Refused { get; set; }
}

public class ConnectComputerRequest
{
    public string OrganizationCode { get; set; } = "medreach";
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    /// <summary>Only used on a new computer. Empty for every running offline outreach.</summary>
    public string? OutreachCode { get; set; }
}

public class NewComputerDto
{
    public bool New { get; set; }
}

public class CloudOutreachDto
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
}

public class DownloadOutreachResultDto
{
    public List<string> Outreaches { get; set; } = [];
    public int Staff { get; set; }
    public int StockItems { get; set; }
    public int Patients { get; set; }
}

public class FieldForwardItemDto
{
    public Guid ClientRecordId { get; set; }
    public string RecordType { get; set; } = string.Empty;
    public string? ClientNumber { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? LastError { get; set; }
    public DateTime CapturedAtUtc { get; set; }
    public DateTime QueuedAtUtc { get; set; }
    public DateTime? UploadedAtUtc { get; set; }
}

public class FieldForwardUploadRequest
{
    public string? CloudApiBaseUrl { get; set; }
    public string OrganizationCode { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public int BatchSize { get; set; } = 40;
}

public class FieldForwardUploadResultDto
{
    public int Attempted { get; set; }
    public int Uploaded { get; set; }
    public int Failed { get; set; }
    public int Remaining { get; set; }
    public string? Message { get; set; }
    public List<FieldForwardItemDto> Failures { get; set; } = [];
}
