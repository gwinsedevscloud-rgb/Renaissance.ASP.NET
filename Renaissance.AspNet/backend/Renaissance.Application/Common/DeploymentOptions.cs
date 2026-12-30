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

    /// <summary>
    /// Letters added to patient numbers issued by this server, so two servers never issue the same one.
    /// Left empty, a LAN laptop derives its own from the computer name and the online server uses none.
    /// </summary>
    public string SiteCode { get; set; } = string.Empty;

    /// <summary>
    /// The code of the one outreach this LAN laptop is for, when two laptops share a Wi-Fi.
    /// Left empty, it works for every running outreach that is set to offline.
    /// </summary>
    public string OutreachCode { get; set; } = string.Empty;

    /// <summary>Default cloud API base URL for post-trip upload (must end with /).</summary>
    public string CloudApiBaseUrl { get; set; } = "https://medreach.ecews.org/api/";
}
