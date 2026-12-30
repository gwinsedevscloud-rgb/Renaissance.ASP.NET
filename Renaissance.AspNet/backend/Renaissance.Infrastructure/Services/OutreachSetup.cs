using System.Text.Json;
using Renaissance.Infrastructure.Persistence;

namespace Renaissance.Infrastructure.Services;

/// <summary>The parts an outreach's setup is copied in, and how a record travels between the online server and an outreach computer.</summary>
public static class OutreachSetup
{
    public const string Organization = "organization", Logo = "logo", Roles = "roles", RoleModules = "role-modules",
        Users = "users", UserModules = "user-modules", Settings = "settings", Modules = "modules", Links = "links",
        Programmes = "programmes", Staff = "staff", Drugs = "drugs", Stock = "stock", StockDays = "stock-days",
        Patients = "patients", Cards = "cards", Tablets = "tablets";

    public static readonly string[] Parts =
    [
        Organization, Logo, Roles, RoleModules, Users, UserModules, Settings, Modules, Links,
        Programmes, Staff, Drugs, Stock, StockDays, Patients, Cards, Tablets
    ];

    public const int PageSize = 2000;

    /// <summary>Column by column, so either side may know a column that the other does not have yet.</summary>
    public static Dictionary<string, JsonElement> ToRow<T>(RenaissanceDbContext db, T record) where T : class
        => db.Model.FindEntityType(typeof(T))!.GetProperties()
            .Where(p => p.PropertyInfo is not null)
            .ToDictionary(p => p.Name, p => JsonSerializer.SerializeToElement(p.PropertyInfo!.GetValue(record), p.ClrType));

    public static T FromRow<T>(RenaissanceDbContext db, Dictionary<string, JsonElement> row) where T : class, new()
    {
        var record = new T();
        foreach (var property in db.Model.FindEntityType(typeof(T))!.GetProperties())
        {
            if (property.PropertyInfo is { } target && row.TryGetValue(property.Name, out var value))
            {
                target.SetValue(record, value.Deserialize(property.ClrType));
            }
        }

        return record;
    }
}
