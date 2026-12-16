using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Messaging;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Messaging;

namespace Iconoclast.App.ViewModels;

// The Contacts and Texts views of the Messages tab: the address book and the conversations, read
// from the phone on the first visit and kept until the phone changes.
public sealed partial class MessageBrowserViewModel : ObservableObject
{
    private readonly DeviceManager _manager;
    private IReadOnlyList<ContactEntry> _contacts = [];
    private IReadOnlyList<PhoneContact> _phoneContacts = [];
    private IReadOnlyList<SmsMessage>? _texts;
    private IReadOnlyList<Conversation> _conversations = [];

    public MessageBrowserViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<ContactRowViewModel> Contacts { get; } = [];
    public ObservableCollection<ConversationViewModel> Conversations { get; } = [];

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyText = "";
    [ObservableProperty] private bool _contactsLoaded;
    [ObservableProperty] private bool _textsLoaded;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string _contactsSummary = "";
    [ObservableProperty] private string _textsSummary = "";
    [ObservableProperty] private bool _contactsUnavailable;
    [ObservableProperty] private bool _textsUnavailable;
    [ObservableProperty] private ConversationViewModel? _selectedConversation;

    [ObservableProperty] private bool _isAddFormOpen;
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _newNumber = "";

    // Contacts from another phone or a vCard file, shown for confirmation before they are written.
    [ObservableProperty] private bool _hasPendingImport;
    [ObservableProperty] private string _importSummary = "";
    [ObservableProperty] private bool _hasContactsToImport;
    public IReadOnlyList<NewContact> PendingImport { get; private set; } = [];

    // Contact writing is open only once this phone's own contacts are known, since duplicates are
    // found against them.
    public bool CanEditContacts => ContactsLoaded && !ContactsUnavailable;
    partial void OnContactsLoadedChanged(bool value) => OnPropertyChanged(nameof(CanEditContacts));
    partial void OnContactsUnavailableChanged(bool value) => OnPropertyChanged(nameof(CanEditContacts));

    [RelayCommand]
    private void ToggleAddForm()
    {
        IsAddFormOpen = !IsAddFormOpen;
        NewName = NewNumber = "";
    }

    [RelayCommand]
    private void CancelImport()
    {
        PendingImport = [];
        HasPendingImport = HasContactsToImport = false;
    }

    // Returns who already has the number, so the caller can refuse a duplicate.
    public string? OwnerOf(string number) => ContactImport.OwnerOf(_phoneContacts, number);

    public void OfferImport(IReadOnlyList<PhoneContact> source, string from)
    {
        var people = AddressBook.Contacts(source).Count;
        PendingImport = ContactImport.MissingOn(source, _phoneContacts);
        var skipped = people - PendingImport.Count;
        ImportSummary = PendingImport.Count == 0
            ? $"All {people} contacts from {from} are already on this phone."
            : $"{PendingImport.Count} of {people} contacts from {from} are missing on this phone"
              + (skipped > 0 ? $" ({skipped} already saved here are skipped)." : ".");
        HasContactsToImport = PendingImport.Count > 0;
        HasPendingImport = true;
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    public Task EnsureContactsAsync(string serial) =>
        ContactsLoaded || IsBusy ? Task.CompletedTask : LoadContactsAsync(serial);

    public Task EnsureTextsAsync(string serial) =>
        TextsLoaded || IsBusy ? Task.CompletedTask : LoadTextsAsync(serial);

    // The two stores are read separately: texts are slow on a phone with thousands of them, and
    // either can be locked on its own, so the Contacts view never waits for (or fails with) texts.
    public async Task LoadContactsAsync(string serial)
    {
        BusyText = "Reading contacts…";
        IsBusy = true;
        try
        {
            SetContacts(await ReadOrNullAsync(() => _manager.GetContactsAsync(serial)));
            if (TextsLoaded)
                SetTexts(_texts);
            ApplyFilter();
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Conversations show contact names, so the address book is read too if it has not been yet.
    public async Task LoadTextsAsync(string serial)
    {
        BusyText = "Reading texts…";
        IsBusy = true;
        try
        {
            if (!ContactsLoaded)
                SetContacts(await ReadOrNullAsync(() => _manager.GetContactsAsync(serial)));
            SetTexts(await ReadOrNullAsync(() => _manager.GetTextMessagesAsync(serial)));
            ApplyFilter();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void SetContacts(IReadOnlyList<PhoneContact>? contacts)
    {
        _phoneContacts = contacts ?? [];
        _contacts = contacts is null ? [] : AddressBook.Contacts(contacts);
        ContactsUnavailable = contacts is null;
        ContactsSummary = contacts is null
            ? "This phone did not let the computer read its contacts."
            : $"{_contacts.Count} contacts, {_contacts.Sum(c => c.Numbers.Count)} numbers.";
        ContactsLoaded = true;
    }

    private void SetTexts(IReadOnlyList<SmsMessage>? texts)
    {
        _texts = texts;
        _conversations = texts is null ? [] : AddressBook.Conversations(texts, _phoneContacts);
        TextsUnavailable = texts is null;
        TextsSummary = texts is null ? "" : $"{_conversations.Count} conversations, {texts.Count} texts.";
        TextsLoaded = true;
    }

    public void Clear()
    {
        _contacts = [];
        _phoneContacts = [];
        _conversations = [];
        CancelImport();
        IsAddFormOpen = false;
        Contacts.Clear();
        Conversations.Clear();
        SelectedConversation = null;
        _texts = null;
        ContactsLoaded = TextsLoaded = false;
        ContactsUnavailable = TextsUnavailable = false;
        ContactsSummary = TextsSummary = "";
        SearchText = "";
    }

    private static async Task<T?> ReadOrNullAsync<T>(Func<Task<T?>> read) where T : class
    {
        try
        {
            return await read();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void ApplyFilter()
    {
        var query = SearchText.Trim();
        var digits = new string(query.Where(char.IsAsciiDigit).ToArray());
        // A few digits are enough to find a number however it was saved ("900 200" finds "+447700900200").
        bool Matches(string text) =>
            query.Length == 0
            || text.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || (digits.Length >= 3 && new string(text.Where(char.IsAsciiDigit).ToArray()).Contains(digits, StringComparison.Ordinal));

        Contacts.Clear();
        foreach (var contact in _contacts.Where(c => Matches(c.Name) || c.Numbers.Any(Matches)))
            Contacts.Add(new ContactRowViewModel(contact));

        var selected = SelectedConversation?.Conversation;
        Conversations.Clear();
        foreach (var conversation in _conversations.Where(c =>
                     Matches(c.Address) || (c.ContactName is { } n && Matches(n)) || c.Messages.Any(m => Matches(m.Body))))
            Conversations.Add(new ConversationViewModel(conversation));
        SelectedConversation = Conversations.FirstOrDefault(c => c.Conversation == selected) ?? Conversations.FirstOrDefault();
    }

    internal static string FormatDate(DateTimeOffset date) =>
        date.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
}

public sealed class ContactRowViewModel(ContactEntry contact)
{
    public string Name => contact.Name;
    public string Numbers => string.Join("   ·   ", contact.Numbers);
    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();
}

public sealed class ConversationViewModel(Conversation conversation)
{
    private const int SnippetLength = 70;

    public Conversation Conversation { get; } = conversation;

    public string Title => Conversation.ContactName ?? Conversation.Address;
    public string Subtitle => Conversation.ContactName is null ? "" : Conversation.Address;
    // A number without a saved name has no meaningful first letter.
    public string Initial => Conversation.ContactName is null && Title.Any(char.IsAsciiDigit) ? "#"
        : Title.Length == 0 ? "?" : Title[..1].ToUpperInvariant();
    public string When => MessageBrowserViewModel.FormatDate(Conversation.Latest.Date);

    public string Snippet
    {
        get
        {
            var body = Conversation.Latest.Body.ReplaceLineEndings(" ");
            if (body.Length > SnippetLength)
                body = body[..SnippetLength] + "…";
            return Conversation.Latest.Incoming ? body : "You: " + body;
        }
    }

    public IReadOnlyList<MessageBubbleViewModel> Messages { get; } =
        conversation.Messages.Select(m => new MessageBubbleViewModel(m)).ToList();
}

public sealed class MessageBubbleViewModel(SmsMessage message)
{
    public string Body => message.Body;
    public string When => MessageBrowserViewModel.FormatDate(message.Date);
    public bool Incoming => message.Incoming;
    public Avalonia.Layout.HorizontalAlignment Alignment =>
        Incoming ? Avalonia.Layout.HorizontalAlignment.Left : Avalonia.Layout.HorizontalAlignment.Right;
    public Avalonia.Media.IBrush Background => Incoming ? IncomingBrush : OutgoingBrush;

    private static readonly Avalonia.Media.IBrush IncomingBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#2A2A32"));
    private static readonly Avalonia.Media.IBrush OutgoingBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#1E4E8C"));
}
