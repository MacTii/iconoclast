using Iconoclast.Application.Messaging;
using Iconoclast.Domain.Messaging;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class AddressBookTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Groups_numbers_per_contact_and_drops_the_same_number_saved_twice()
    {
        PhoneContact[] rows =
        [
            new("Tom", "+44 7700 900678", "7"),
            new("Tom", "07700900678", "7"),
            new("Tom", "+44 20 7946 0102", "7"),
            new("anna", "+44 7700 900567", "3"),
        ];

        var contacts = AddressBook.Contacts(rows);

        Assert.Equal(["anna", "Tom"], contacts.Select(c => c.Name));
        Assert.Equal(["+44 7700 900678", "+44 20 7946 0102"], contacts[1].Numbers);
    }

    [Fact]
    public void Threads_texts_by_number_however_it_is_written_and_names_saved_senders()
    {
        SmsMessage[] texts =
        [
            new("07700 900678", Day, true, "Match tomorrow?"),
            new("+447700900678", Day.AddHours(1), false, "Sure"),
            new("MyBank", Day.AddDays(1), true, "Code 1234"),
        ];

        var threads = AddressBook.Conversations(texts, [new PhoneContact("Tom", "+44 7700 900678")]);

        Assert.Equal(2, threads.Count);
        Assert.Equal("MyBank", threads[0].Address);
        Assert.Null(threads[0].ContactName);
        Assert.Equal("Tom", threads[1].ContactName);
        Assert.Equal(["Match tomorrow?", "Sure"], threads[1].Messages.Select(m => m.Body));
    }
}
