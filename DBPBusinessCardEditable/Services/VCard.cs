using System.Text;
using DBPBusinessCardEditable.Models;

namespace DBPBusinessCardEditable.Services;

/// <summary>
/// Builds a contact (vCard 3.0) from a card, for the "Save Contact" QR code.
/// The contact details are stored INSIDE the QR code, so a phone can save the contact
/// even with no internet and no access to the eCard website.
/// Only fields the employee chose to show are included. The photo is left out
/// (too big for a QR code).
/// </summary>
public static class VCard
{
    private static bool Has(bool show, string? v) => show && !string.IsNullOrWhiteSpace(v);

    /// <summary>
    /// The name the contact is saved under (same rule everywhere: QR, card button, published page):
    ///  - Preferred name AND full name shown: "Preferred (Full Name)", e.g. "Sonny (Israel D. De Castro Jr.)".
    ///    Both are in the name itself, because many phones / QR scanner apps drop other fields such as Notes.
    ///  - Only one of them shown: that one.
    /// </summary>
    public static string ContactName(CardProfile p)
    {
        bool hasNick = Has(p.ShowPreferredName, p.PreferredName);
        bool hasFull = Has(p.ShowName, p.Name);
        if (hasNick && hasFull)
        {
            var nick = p.PreferredName.Trim();
            var full = p.Name.Trim();
            return string.Equals(nick, full, StringComparison.OrdinalIgnoreCase) ? full : $"{nick} ({full})";
        }
        return hasNick ? p.PreferredName.Trim() : hasFull ? p.Name.Trim() : "DBP Employee";
    }

    /// <summary>
    /// The contact's name lines. N carries the same name as FN because iPhones show N, not FN.
    /// </summary>
    public static IEnumerable<string> NameLines(CardProfile p)
    {
        var name = ContactName(p);
        yield return "N:;" + Esc(name) + ";;;";       // as the given name (names are not split reliably)
        yield return "FN:" + Esc(name);
    }

    public static string Build(CardProfile p, string? cardUrl)
    {
        var sb = new StringBuilder();
        void Line(string s) => sb.Append(s).Append("\r\n");

        Line("BEGIN:VCARD");
        Line("VERSION:3.0");
        foreach (var l in NameLines(p)) Line(l);

        if (Has(p.ShowOrg, p.Org))
            Line("ORG:" + Esc(p.Org) + (Has(p.ShowDepartment, p.Department) ? ";" + Esc(p.Department) : ""));
        else if (Has(p.ShowDepartment, p.Department))
            Line("ORG:;" + Esc(p.Department));
        if (Has(p.ShowTitle, p.Title))   Line("TITLE:" + Esc(p.Title));
        if (Has(p.ShowPhone, p.Phone))   Line("TEL;TYPE=CELL,VOICE:" + Esc(p.Phone));
        if (Has(p.ShowEmail, p.Email))   Line("EMAIL;TYPE=INTERNET,WORK:" + Esc(p.Email));
        if (Has(p.ShowOffice, p.Office)) Line("ADR;TYPE=WORK:;;" + Esc(p.Office) + ";;;;");

        // The link to the online card is left out of the saved contact for now (phones list it as "homepage").
        // Only links the employee chose to show (GitHub, LinkedIn, website) are added.
        if (Has(p.ShowGitHub, p.GitHub)       && SafeLinks.IsWebUrl(p.GitHub))    Line("URL:" + Esc(p.GitHub));
        if (Has(p.ShowLinkedIn, p.LinkedIn)   && SafeLinks.IsWebUrl(p.LinkedIn))  Line("URL:" + Esc(p.LinkedIn));
        if (Has(p.ShowPortfolio, p.Portfolio) && SafeLinks.IsWebUrl(p.Portfolio)) Line("URL:" + Esc(p.Portfolio));

        Line("END:VCARD");
        return sb.ToString();
    }

    /// <summary>vCard text escaping: \ ; , and line breaks (so a field cannot add fake lines).</summary>
    private static string Esc(string? v) =>
        (v ?? "").Trim()
            .Replace("\\", "\\\\")
            .Replace(";", "\\;")
            .Replace(",", "\\,")
            .Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\n");
}
