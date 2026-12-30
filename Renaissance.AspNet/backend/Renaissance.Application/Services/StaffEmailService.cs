using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public enum SignInEmailKind
{
    Welcome,
    Reminder,
    NewPassword
}

public interface IStaffEmailService
{
    /// <summary>MedReach only: whether staff can be sent their sign-in details.</summary>
    bool AppliesTo(Guid? tenantId);

    /// <summary>
    /// Sends a staff member their sign-in details and what outreach they are on. No password means they keep their own.
    /// Returns null when it was sent, or else why not.
    /// </summary>
    Task<string?> SendSignInDetailsAsync(AppUser user, string roleName, string? password, SignInEmailKind kind, CancellationToken cancellationToken = default);

    /// <summary>The message with a link for choosing a new password.</summary>
    EmailMessage ResetLink(AppUser user, string code);
}

public class StaffEmailService(IApplicationDbContext db, IEmailSender sender) : IStaffEmailService
{
    public bool AppliesTo(Guid? tenantId) => tenantId == Tenant.DefaultTenantId;

    /// <summary>The address tidied up, or null when none was given.</summary>
    public static string? Tidy(string? email)
    {
        var text = email?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return null;
        }

        return text.Length <= 254 && MailAddress.TryCreate(text, out var address) && address.Address == text
               && address.Host.Contains('.') && !text.Any(char.IsWhiteSpace)
            ? text
            : throw new InvalidOperationException($"{text} is not a valid email address.");
    }

    public async Task<string?> SendSignInDetailsAsync(
        AppUser user, string roleName, string? password, SignInEmailKind kind, CancellationToken cancellationToken = default)
    {
        if (user.Email is null)
        {
            return "This person has no email address.";
        }

        var code = await db.Tenants.AsNoTracking().Where(t => t.Id == user.TenantId).Select(t => t.Code).FirstOrDefaultAsync(cancellationToken)
            ?? string.Empty;
        var outreaches = await db.CareProgramStaff.AsNoTracking()
            .Where(s => s.UserId == user.Id && !s.CareProgram!.Archived
                && (s.CareProgram.Status == CareProgramStatus.Active || s.CareProgram.Status == CareProgramStatus.Draft))
            .OrderBy(s => s.CareProgram!.StartDate)
            .Select(s => s.CareProgram!)
            .ToListAsync(cancellationToken);

        // The outreach code opens the right outreach at once. With more than one, or none, the plain name works everywhere.
        var full = outreaches.Where(p => p.ProgramType != CareProgramType.Secondary && p.OutreachCode.Length > 0).ToList();
        var userName = full.Count == 1 ? $"{user.UserName}@{full[0].OutreachCode}" : user.UserName;

        var intro = kind switch
        {
            SignInEmailKind.Welcome when outreaches.Count > 0 =>
                $"Welcome to the team. A MedReach account has been created for you so that you can record your work on {Join(outreaches.Select(p => p.Name))}. Your sign-in details are below.",
            SignInEmailKind.Welcome => "Welcome to the team. A MedReach account has been created for you. Your sign-in details are below.",
            SignInEmailKind.NewPassword => "Your MedReach password has been reset. Please use the new details below. Your old password no longer works.",
            _ => "Here are your MedReach sign-in details again, as requested."
        };

        var signIn = new List<(string, string)>();
        if (sender.SignInUrl.Length > 0)
        {
            signIn.Add(("Web address", $"{sender.SignInUrl}/login"));
        }

        signIn.Add(("Organization code", code));
        signIn.Add(("Username", userName));
        signIn.Add(("Password", password ?? "The one you chose yourself"));
        signIn.Add(("Your role", roleName));

        var sections = new List<(string, List<(string, string)>)> { ("Your sign-in details", signIn) };
        foreach (var p in outreaches)
        {
            var rows = new List<(string, string)> { ("Programme", ProgrammeName(p.ProgramType)) };
            if (!string.IsNullOrWhiteSpace(p.TargetCommunity))
            {
                rows.Add(("Location", p.TargetCommunity.Trim()));
            }

            rows.Add(("Dates", Dates(p.StartDate, p.EndDate)));
            if (p.Status == CareProgramStatus.Draft)
            {
                rows.Add(("Note", "This outreach has not been started yet. You can sign in to it once it starts."));
            }

            sections.Add((p.Name, rows));
        }

        var notes = new List<string>();
        if (password is not null)
        {
            notes.Add(user.TenantId == Tenant.DefaultTenantId
                ? "Please choose your own password soon. After you sign in, use Change password in the menu under your name. MedReach will remind you until you do."
                : "You will be asked to choose your own password the first time you sign in. The password above then stops working.");
        }
        else
        {
            notes.Add("If you have forgotten your password, choose \"Forgot password?\" on the sign-in page or ask your M&E Officer to reset it.");
        }

        notes.Add("Please keep these details private. Patient records are confidential, and everything you record is saved under your name.");
        notes.Add("If you were not expecting this message, please tell your M&E Officer.");

        var subject = kind switch
        {
            SignInEmailKind.NewPassword => "Your MedReach password has been reset",
            SignInEmailKind.Welcome when outreaches.Count == 1 => $"Welcome to {outreaches[0].Name}: your MedReach sign-in details",
            _ => "Your MedReach sign-in details"
        };
        return await sender.SendAsync(Build(user.Email, user.FullName, subject, intro, sections, notes, "Sign in to MedReach",
            sender.SignInUrl.Length > 0 ? $"{sender.SignInUrl}/login" : null), cancellationToken);
    }

    public EmailMessage ResetLink(AppUser user, string code) => Build(
        user.Email!, user.FullName,
        "Choose a new MedReach password",
        "We received a request to reset the password of your MedReach account. Use the button below to choose a new one.",
        [],
        [
            "The link works once and for one hour only.",
            "If you did not ask for this, you can ignore this message. Your password stays the same."
        ],
        "Choose a new password",
        $"{sender.SignInUrl}/forgot-password?code={Uri.EscapeDataString(code)}");

    /// <summary>The message that asks somebody to fill in an outreach's feedback form.</summary>
    public static EmailMessage FeedbackRequest(string to, string outreach, string link) => Build(
        to, "participant",
        $"How was {outreach}? Please tell us",
        $"Thank you for taking part in {outreach}. Your feedback will help improve future health services in the community. Please use the button below to answer a few short questions.",
        [],
        [
            "It takes about 3 minutes. You do not need an account or a password.",
            "All responses are treated confidentially."
        ],
        "Give your feedback",
        link);

    private static string ProgrammeName(CareProgramType type) => type switch
    {
        CareProgramType.Primary => "Health-in-Motion (HIM)",
        CareProgramType.VisionFirstPlus => "Vision First Plus (VF+)",
        _ => "Side activity"
    };

    private static string Dates(DateTime start, DateTime end)
    {
        var last = end.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        return start.Date == end.Date ? last : $"{start.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)} to {last}";
    }

    private static string Join(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count < 2 ? string.Concat(list) : $"{string.Join(", ", list.SkipLast(1))} and {list[^1]}";
    }

    /// <summary>One look for every message, with styles on each element because mail programs drop style sheets.</summary>
    private static EmailMessage Build(
        string to, string name, string subject, string intro, List<(string Title, List<(string Label, string Value)> Rows)> sections,
        List<string> notes, string button, string? link)
    {
        static string H(string text) => WebUtility.HtmlEncode(text);

        var text = new StringBuilder().AppendLine($"Dear {name},").AppendLine().AppendLine(intro).AppendLine();
        var body = new StringBuilder();
        foreach (var (title, rows) in sections)
        {
            text.AppendLine(title);
            body.Append($"""<h2 style="margin:26px 0 8px;font-size:16px;color:#0b5d33;">{H(title)}</h2><table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="border-collapse:collapse;border:1px solid #dbe7e0;">""");
            foreach (var (label, value) in rows)
            {
                text.AppendLine($"  {label}: {value}");
                body.Append($"""<tr><td style="padding:9px 12px;border-bottom:1px solid #e6efe9;color:#56655c;font-size:14px;width:38%;vertical-align:top;">{H(label)}</td><td style="padding:9px 12px;border-bottom:1px solid #e6efe9;color:#17231c;font-size:14px;font-weight:bold;word-break:break-word;">{H(value)}</td></tr>""");
            }

            text.AppendLine();
            body.Append("</table>");
        }

        if (link is not null)
        {
            text.AppendLine($"{button}: {link}").AppendLine();
            body.Append($"""<p style="margin:26px 0;"><a href="{H(link)}" style="display:inline-block;padding:12px 24px;border-radius:6px;background:#0b8f4d;color:#ffffff;font-size:15px;font-weight:bold;text-decoration:none;">{H(button)}</a></p>""");
        }

        body.Append("""<ul style="margin:20px 0 0;padding-left:20px;color:#56655c;font-size:14px;line-height:1.6;">""");
        foreach (var note in notes)
        {
            text.AppendLine($"- {note}");
            body.Append($"<li>{H(note)}</li>");
        }

        body.Append("</ul>");
        text.AppendLine().AppendLine("Kind regards,").AppendLine("The MedReach Team");

        var html = $"""
            <!DOCTYPE html><html lang="en"><body style="margin:0;padding:0;background:#f2f6f4;font-family:Arial,Helvetica,sans-serif;">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f2f6f4;"><tr><td align="center" style="padding:24px 12px;">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:600px;background:#ffffff;border:1px solid #dbe7e0;">
            <tr><td style="padding:20px 28px;background:#0b5d33;color:#ffffff;font-size:20px;font-weight:bold;">MedReach</td></tr>
            <tr><td style="padding:26px 28px;color:#17231c;font-size:15px;line-height:1.6;">
            <p style="margin:0 0 14px;">Dear {H(name)},</p><p style="margin:0;">{H(intro)}</p>
            {body}
            <p style="margin:24px 0 0;">Kind regards,<br><strong>The MedReach Team</strong></p>
            </td></tr></table>
            <p style="margin:14px 0 0;color:#6f7d75;font-size:12px;">This message was sent automatically by MedReach.</p>
            </td></tr></table></body></html>
            """;
        return new EmailMessage(to, name, subject, text.ToString(), html);
    }
}
