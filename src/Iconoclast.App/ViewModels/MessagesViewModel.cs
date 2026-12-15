using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Iconoclast.Application.Messaging;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Messaging;
using Iconoclast.Domain.Security;

namespace Iconoclast.App.ViewModels;

// The Messages tab: scam texts and address-book clutter. It never scans on its own when a phone
// connects, because reading someone's texts should be a deliberate click.
public sealed partial class MessagesViewModel : ObservableObject
{
    private readonly DeviceManager _manager;

    public MessagesViewModel(DeviceManager manager)
    {
        _manager = manager;
        Browser = new MessageBrowserViewModel(manager);
    }

    public MessageBrowserViewModel Browser { get; }

    // The phone the tab is showing; the owner knows which one is selected.
    public Func<string?>? SerialProvider { get; set; }

    // Review (scam check), Contacts or Texts; the radio buttons keep exactly one of them on.
    [ObservableProperty] private bool _isReviewMode = true;
    [ObservableProperty] private bool _isContactsMode;
    [ObservableProperty] private bool _isTextsMode;

    // The address book and texts are read on the first visit to their view, never on connect.
    partial void OnIsContactsModeChanged(bool value)
    {
        if (value && SerialProvider?.Invoke() is { } serial)
            _ = Browser.EnsureContactsAsync(serial);
    }

    partial void OnIsTextsModeChanged(bool value)
    {
        if (value && SerialProvider?.Invoke() is { } serial)
            _ = Browser.EnsureTextsAsync(serial);
    }

    public ObservableCollection<MessageFindingViewModel> Findings { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowIntro))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowIntro), nameof(ShowAllClear))]
    private bool _hasScanned;

    // Empty-state hints, so the area under the toolbar is never just blank.
    public bool ShowIntro => !HasScanned && !IsBusy;
    public bool ShowAllClear => HasScanned && Findings.Count == 0;
    [ObservableProperty] private string _status =
        "Check texts for scams (links from strangers, shortened links, pressure to pay or log in) and the "
        + "address book for duplicates and premium-rate numbers. Everything stays on this computer.";
    [ObservableProperty] private string _textsRead = "–";
    [ObservableProperty] private string _contactsRead = "–";
    [ObservableProperty] private int _suspiciousTexts;
    [ObservableProperty] private int _contactIssues;

    public async Task ScanAsync(string serial)
    {
        IsBusy = true;
        Status = "Reading texts and contacts…";
        try
        {
            var report = await _manager.ScanMessagesAsync(serial);
            Findings.Clear();
            foreach (var finding in report.Findings)
                Findings.Add(new MessageFindingViewModel(finding));

            TextsRead = report.TextCount?.ToString() ?? "No access";
            ContactsRead = report.ContactCount?.ToString() ?? "No access";
            SuspiciousTexts = report.Findings.Count(f => f.Severity is FindingSeverity.High or FindingSeverity.Medium);
            ContactIssues = report.Findings.Count(f => f.Date is null);
            HasScanned = true;
            Status = report.TextCount is null
                ? "This phone does not let ADB read texts; many do not, whatever their Android version. Contacts were checked."
                : SuspiciousTexts == 0
                    ? "No suspicious texts found. Nothing was changed on the phone."
                    : "Suspicious texts first. Do not open their links; delete them on the phone and block the sender.";
        }
        catch (Exception ex)
        {
            Status = $"Scan failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<string?> ExportContactsAsync(string serial) =>
        await _manager.GetContactsAsync(serial) is { } contacts ? MessageExport.ToVCard(contacts) : null;

    public async Task<string?> ExportTextsAsync(string serial) =>
        await _manager.GetTextMessagesAsync(serial) is { } texts ? MessageExport.ToCsv(texts) : null;

    public void Clear()
    {
        Browser.Clear();
        Findings.Clear();
        HasScanned = false;
        TextsRead = ContactsRead = "–";
        SuspiciousTexts = ContactIssues = 0;
    }
}

public sealed class MessageFindingViewModel(MessageFinding finding)
{
    public MessageFinding Finding { get; } = finding;
    public string SeverityText => Finding.Severity.ToString().ToUpperInvariant();
    public string When => Finding.Date?.ToString("g") ?? "Contacts";
    public string Reasons => string.Join(Environment.NewLine, Finding.Reasons.Select(r => "• " + r));
    public IBrush SeverityColor { get; } = new SolidColorBrush(Color.Parse(finding.Severity switch
    {
        FindingSeverity.High => "#EF5350",
        FindingSeverity.Medium => "#FFB74D",
        FindingSeverity.Low => "#64B5F6",
        _ => "#9E9E9E"
    }));
}
