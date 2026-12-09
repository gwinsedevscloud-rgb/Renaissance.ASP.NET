namespace Renaissance.Application.DTOs;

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

public class UpdateLanSettingsRequest
{
    public string WebAccessUrl { get; set; } = string.Empty;
    public string ApiAccessUrl { get; set; } = string.Empty;
}

public class LanSettingsDto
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
    public IReadOnlyList<string> LocalIpAddresses { get; set; } = [];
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
    public IReadOnlyList<string> SetupSteps { get; set; } = [];
}
