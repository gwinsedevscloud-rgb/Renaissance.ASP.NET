namespace Renaissance.Application.Common;

/// <summary>The medicines a MedReach programme's drug list starts with. Administrators change the list in the app.</summary>
public static class StandardDrugs
{
    public static IReadOnlyList<ListedDrug> All { get; } = Build();

    private static List<ListedDrug> Build()
    {
        var catalog = FieldCatalogBuilder.Build();
        var drugs = catalog.Drugs
            .Select(d => Drug(d.Category, d.Name, d.Dosage, d.Frequency, d.Duration))
            .ToList();

        // On the web formulary but never sent to tablets.
        drugs.AddRange(
        [
            Drug("Antidiabetic", "Insulin NPH", "10 units", "Twice daily", "30 days"),
            Drug("Analgesic", "Tramadol", "50 mg", "Twice daily", "3 days"),
            Drug("Antiretroviral", "TDF/3TC/DTG (TLD)", "One tablet", "Once daily", "Continuous"),
            Drug("Antiretroviral", "TDF/3TC/EFV", "One tablet", "Once daily at night", "Continuous"),
            Drug("Antiretroviral", "AZT/3TC/NVP", "One tablet", "Twice daily", "Continuous"),
            Drug("Antitubercular", "RHZE (4FDC)", "Fixed-dose combination", "Once daily", "2 months (intensive phase)"),
            Drug("Antitubercular", "Isoniazid + Rifampicin", "Fixed-dose combination", "Once daily", "4 months (continuation phase)"),
            Drug("Antitubercular", "Pyridoxine (Vitamin B6)", "25 mg", "Once daily", "6 months"),
            Drug("Antenatal", "Magnesium Sulphate", "4 g IV loading", "Single dose", "Once"),
            Drug("Antiglaucoma", "Brimonidine eye drops", "0.2%", "Twice daily", "30 days"),
            Drug(Medicines.Net, Medicines.NetName, "1 net", "Once", "Single issue")
        ]);
        drugs.AddRange(catalog.EyeMedications.Select(name => Drug(Medicines.EyeCare, name)));
        return drugs;
    }

    private static ListedDrug Drug(string category, string name, string dosage = "", string frequency = "", string duration = "")
        => new() { Category = category, Name = name, Dosage = dosage, Frequency = frequency, Duration = duration };
}
