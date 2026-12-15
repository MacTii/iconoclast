using System.Text.RegularExpressions;
using Iconoclast.Domain.Messaging;
using Iconoclast.Domain.Security;

namespace Iconoclast.Application.Messaging;

// Heuristics for smishing (scam texts) and address-book clutter. Everything runs locally: no number
// or message is looked up online. Texts from saved contacts are trusted, because the point is to
// catch strangers impersonating a courier, a bank or an operator.
public static partial class MessageAnalyzer
{
    private const int MaxDetailLength = 300;

    // Shorteners hide the real destination, which is why phishing texts favour them.
    private static readonly string[] Shorteners =
    [
        "bit.ly", "tinyurl.com", "t.co", "goo.gl", "is.gd", "cutt.ly", "rb.gy", "shorturl.at",
        "t.ly", "ow.ly", "tiny.cc", "s.id", "v.gd", "rebrand.ly"
    ];

    // Lower-case stems, English and Polish, of what scam texts ask for: pay, log in, act now.
    private static readonly string[] PressureWords =
    [
        "verify", "suspend", "locked", "unpaid", "payment", "pay now", "confirm your", "log in", "login",
        "password", "parcel", "package", "delivery", "customs", "refund", "prize", "you won", "urgent",
        "dopłat", "zapłać", "płatnoś", "zablokow", "wstrzyman", "paczk", "przesyłk", "kurier", "zaloguj",
        "potwierdź", "weryfik", "zwrot", "wygrał", "nagrod", "pilne", "blik", "zaległ"
    ];

    public static IReadOnlyList<MessageFinding> Analyze(IEnumerable<SmsMessage> texts, IEnumerable<PhoneContact> contacts)
    {
        var contactList = contacts.ToList();
        var known = contactList.Select(c => PhoneNumbers.Key(c.Number)).Where(k => k.Length > 0).ToHashSet(StringComparer.Ordinal);
        var textList = texts.ToList();

        return AnalyzeTexts(textList, known)
            .Concat(AnalyzeShortNumbers(textList))
            .Concat(AnalyzeContacts(contactList))
            .OrderBy(f => f.Severity)
            .ThenByDescending(f => f.Date)
            .ToList();
    }

    private static IEnumerable<MessageFinding> AnalyzeTexts(List<SmsMessage> texts, HashSet<string> known)
    {
        foreach (var text in texts.Where(t => t.Incoming && !known.Contains(PhoneNumbers.Key(t.Address))))
        {
            var links = LinkPattern().Matches(text.Body).Select(m => m.Value.ToLowerInvariant()).ToList();
            if (links.Count == 0)
                continue;

            var reasons = new List<string> { "Contains a link and the sender is not in your contacts" };
            var severity = FindingSeverity.Medium;

            if (links.Any(IsShortened))
            {
                reasons.Add("The link is shortened, which hides where it really leads");
                severity = FindingSeverity.High;
            }
            if (links.Any(l => IpLinkPattern().IsMatch(l)))
            {
                reasons.Add("The link points to a bare IP address instead of a website name");
                severity = FindingSeverity.High;
            }
            var body = text.Body.ToLowerInvariant();
            if (PressureWords.Any(w => body.Contains(w, StringComparison.Ordinal)))
            {
                reasons.Add("It asks you to pay, log in or act quickly, as scam texts do");
                severity = FindingSeverity.High;
            }

            yield return new MessageFinding(severity, text.Address, Shorten(text.Body), reasons, text.Date);
        }
    }

    // Short codes are how premium-rate SMS services charge; one finding per number, not per text.
    private static IEnumerable<MessageFinding> AnalyzeShortNumbers(List<SmsMessage> texts) =>
        texts.Where(t => !t.Incoming && ShortCodePattern().IsMatch(t.Address))
            .GroupBy(t => t.Address)
            .Select(g => new MessageFinding(
                FindingSeverity.Low,
                g.Key,
                Shorten(g.OrderByDescending(t => t.Date).First().Body),
                [$"{Count(g.Count(), "text")} sent to this short number; short numbers are often premium-rate"],
                g.Max(t => t.Date)));

    private static IEnumerable<MessageFinding> AnalyzeContacts(List<PhoneContact> contacts)
    {
        foreach (var group in contacts.GroupBy(c => PhoneNumbers.Key(c.Number)).Where(g => g.Key.Length > 0 && g.Count() > 1))
        {
            var names = group.Select(c => c.Name).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
            var numbers = string.Join(", ", group.Select(c => c.Number).Distinct());
            var entries = group.Select(c => c.ContactId ?? c.Name).Distinct(StringComparer.Ordinal).Count();

            // Separate entries for one number are real clutter; one entry listing the number twice
            // (usually once with +48 and once without) mostly comes from syncing, so it ranks lower.
            if (entries > 1)
                yield return new MessageFinding(FindingSeverity.Low, string.Join(", ", names), numbers,
                    [$"The same number is saved as {entries} separate contacts; merge them in the Contacts app"]);
            else
                yield return new MessageFinding(FindingSeverity.Info, names[0], numbers,
                    [$"This contact lists the same number {group.Count()} times, written differently"]);
        }

        foreach (var contact in contacts.Where(c => IsPremiumRate(c.Number)))
            yield return new MessageFinding(
                FindingSeverity.Low, contact.Name, contact.Number,
                ["A premium-rate or satellite number: calls and texts to it can be expensive"]);
    }

    private static bool IsPremiumRate(string number)
    {
        var digits = new string(number.Where(char.IsAsciiDigit).ToArray());
        var international = number.TrimStart().StartsWith('+') || digits.StartsWith("00", StringComparison.Ordinal);
        if (digits.StartsWith("00", StringComparison.Ordinal))
            digits = digits[2..];

        // +882/+883 are international networks billed at satellite rates; 70x is Poland's premium range.
        return (international && (digits.StartsWith("882", StringComparison.Ordinal) || digits.StartsWith("883", StringComparison.Ordinal)))
            || (international && digits.StartsWith("4870", StringComparison.Ordinal))
            || (!international && digits.Length == 9 && digits.StartsWith("70", StringComparison.Ordinal));
    }

    private static bool IsShortened(string link)
    {
        var host = link.Replace("https://", "").Replace("http://", "").Replace("www.", "").Split('/')[0];
        return Shorteners.Contains(host, StringComparer.Ordinal);
    }

    private static string Shorten(string body) =>
        body.Length <= MaxDetailLength ? body : body[..MaxDetailLength] + "…";

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

    [GeneratedRegex(@"(?:https?://|www\.)[^\s]+|\b[a-z0-9-]+(?:\.[a-z0-9-]+)*\.(?:com|net|org|info|xyz|top|online|site|shop|club|live|link|click|app|pl|eu|ru|cn|io|me|co|ly|gl|at|gd|cc|id)(?:/[^\s]*)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"^(?:https?://)?\d{1,3}(?:\.\d{1,3}){3}")]
    private static partial Regex IpLinkPattern();

    [GeneratedRegex(@"^\d{4,6}$")]
    private static partial Regex ShortCodePattern();
}
