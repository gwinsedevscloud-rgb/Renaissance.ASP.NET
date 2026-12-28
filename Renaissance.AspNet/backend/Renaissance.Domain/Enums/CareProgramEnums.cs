namespace Renaissance.Domain.Enums;

public enum CareProgramStatus
{
    Draft = 0,
    Active = 1,
    Ended = 2
}

public enum PatientIdMode
{
    AutoSerial = 0,
    PreGenerated = 1
}

public enum ProgramPatientIdStatus
{
    Available = 0,
    Registered = 1,
    Voided = 2
}

public enum CareProgramType
{
    /// <summary>A full programme with its own registration and patient flow. MedReach calls it Health-in-Motion (HIM).</summary>
    Primary = 0,
    /// <summary>An activity that runs beside a full programme.</summary>
    Secondary = 1,
    /// <summary>MedReach's second full programme, Vision First Plus (VF+). Several HIM and VF+ outreaches can run at the same time.</summary>
    VisionFirstPlus = 2
}
