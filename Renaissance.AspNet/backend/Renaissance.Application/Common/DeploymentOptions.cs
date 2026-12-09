namespace Renaissance.Application.Common;

public class DeploymentOptions
{
    public const string SectionName = "Deployment";

    public int ApiPort { get; set; } = 5280;
    public int WebPort { get; set; } = 5281;
    public int FieldPort { get; set; } = 5121;
    public string BindAddress { get; set; } = "0.0.0.0";
    public bool AllowLanAccess { get; set; } = true;
    public List<string> CorsAllowedOrigins { get; set; } = [];

    /// <summary>
    /// When true, successful Field pushes are queued for later upload to the cloud (LAN laptop mode).
    /// </summary>
    public bool EnableCloudUpload { get; set; }

    /// <summary>Default cloud API base URL for post-trip upload (must end with /).</summary>
    public string CloudApiBaseUrl { get; set; } = "https://medreach.ecews.org/api/";
}
