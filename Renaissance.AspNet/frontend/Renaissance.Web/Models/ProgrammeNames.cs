namespace Renaissance.Web.Models;

/// <summary>What MedReach calls its programmes and their service points.</summary>
public static class ProgrammeNames
{
    public static string Full(CareProgramType type) => type switch
    {
        CareProgramType.Primary => "Health-in-Motion (HIM)",
        CareProgramType.VisionFirstPlus => "Vision First Plus (VF+)",
        _ => "VF+ activity"
    };

    public static string Short(CareProgramType type) => type switch
    {
        CareProgramType.Primary => "HIM",
        CareProgramType.VisionFirstPlus => "VF+",
        _ => "VF+ activity"
    };

    public static string Icon(CareProgramType type)
        => type == CareProgramType.VisionFirstPlus ? "bi-eye" : "bi-heart-pulse";

    public static string ServicePoint(AppModule module) => module switch
    {
        AppModule.Clients => "Registration",
        AppModule.Triage => "Nursing Triage",
        AppModule.Consultations => "General Consultation",
        AppModule.Dental => "Dental Care",
        AppModule.Optometrists => "Eyecare",
        AppModule.Ophthalmologists => "Ophthalmology",
        _ => ModuleNav.DisplayName(module)
    };
}
