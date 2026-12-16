using Iconoclast.Application.Messaging;
using Iconoclast.Domain.Messaging;
using Iconoclast.Domain.Security;
using Iconoclast.Infrastructure.Android;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class MessagesTests
{
    private static readonly DateTimeOffset When = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ParseContentRows_KeepsCommasAndLineBreaksInTheLastField()
    {
        var output = """
            Row: 0 address=+447700900200, date=1764590400000, type=1, body=Hi, are you there?
            Second line, still the body
            Row: 1 address=7255, date=1764590500000, type=2, body=NULL
            """;

        var rows = AndroidOutputParser.ParseContentRows(output, ["address", "date", "type", "body"]);

        Assert.Equal(2, rows.Count);
        Assert.Equal("Hi, are you there?\nSecond line, still the body", rows[0]["body"]);
        Assert.Equal("1", rows[0]["type"]);
        Assert.Null(rows[1]["body"]);
    }

    [Fact]
    public void ParseContentRows_ReturnsNothingForAnEmptyProvider()
    {
        Assert.Empty(AndroidOutputParser.ParseContentRows("No result found.\n", ["data1", "display_name"]));
    }

    [Theory]
    [InlineData("Error while accessing provider:sms\njava.lang.SecurityException: Permission Denial", true)]
    [InlineData("No result found.", false)]
    public void IsContentAccessDenied_SpotsTheProviderRefusing(string output, bool denied)
    {
        Assert.Equal(denied, AndroidOutputParser.IsContentAccessDenied(output));
    }

    [Fact]
    public void Analyze_RatesScamTextsAndTrustsContacts()
    {
        SmsMessage[] texts =
        [
            new("+447700900123", When, true, "Your parcel is waiting, pay the fee: bit.ly/abc"),
            new("+447700900512", When, true, "New number, photos at www.photo-share.site/k"),
            new("+44 7700 900200", When, true, "Recipe: www.example.com/soup"),
            new("MyBank", When, true, "Your code is 482913.")
        ];
        PhoneContact[] contacts = [new("Mum", "07700900200")];

        var findings = MessageAnalyzer.Analyze(texts, contacts);

        Assert.Equal(2, findings.Count);
        Assert.Equal(("+447700900123", FindingSeverity.High), (findings[0].Subject, findings[0].Severity));
        Assert.Equal(("+447700900512", FindingSeverity.Medium), (findings[1].Subject, findings[1].Severity));
    }

    [Fact]
    public void Analyze_GroupsTextsSentToShortNumbers()
    {
        SmsMessage[] texts = [new("7255", When, false, "YES"), new("7255", When.AddDays(-7), false, "YES")];

        var finding = Assert.Single(MessageAnalyzer.Analyze(texts, []));

        Assert.Equal(FindingSeverity.Low, finding.Severity);
        Assert.StartsWith("2 texts", finding.Reasons[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Analyze_FindsDuplicateAndPremiumRateContacts()
    {
        PhoneContact[] contacts =
        [
            new("Anna", "+44 7700 900567", "1"),
            new("Anna (work)", "07700900567", "2"),
            new("Tom", "+44 7700 900678", "3"),
            new("Tom", "07700-900-678", "3"),
            new("Quiz line", "701 234 567"),
            new("Sat phone", "+882 1612 3456"),
            new("Dentist", "+44 20 7946 0123")
        ];

        var findings = MessageAnalyzer.Analyze([], contacts);

        Assert.Contains(findings, f => f.Subject == "Anna, Anna (work)" && f.Severity == FindingSeverity.Low);
        Assert.Contains(findings, f => f.Subject == "Tom" && f.Severity == FindingSeverity.Info);
        Assert.Contains(findings, f => f.Subject == "Quiz line" && f.Severity == FindingSeverity.Low);
        Assert.Contains(findings, f => f.Subject == "Sat phone" && f.Severity == FindingSeverity.Low);
        Assert.DoesNotContain(findings, f => f.Subject == "Dentist");
    }

    [Fact]
    public void ToVCard_MergesNumbersOfOneContactAndEscapesText()
    {
        var vcard = MessageExport.ToVCard(
        [
            new("Smith, John", "+44 7700 900200", "7"),
            new("Smith, John", "07700-900-200", "7"),
            new("Smith, John", "+44 20 7946 0123", "7")
        ]);

        Assert.Equal(1, vcard.Split("BEGIN:VCARD").Length - 1);
        Assert.Equal(2, vcard.Split("TEL;").Length - 1);
        Assert.Contains("FN:Smith\\, John\r\n", vcard, StringComparison.Ordinal);
    }

    [Fact]
    public void ToCsv_QuotesFieldsAndDefusesFormulas()
    {
        var csv = MessageExport.ToCsv([new("+447700900200", When, true, "=HYPERLINK(\"x\")")]);

        Assert.Contains("\"+447700900200\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", csv, StringComparison.Ordinal);
    }
}
