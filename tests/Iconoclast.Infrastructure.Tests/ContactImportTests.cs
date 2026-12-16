using Iconoclast.Application.Messaging;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Messaging;
using Iconoclast.Infrastructure.Android;
using Iconoclast.Infrastructure.Catalog;
using Iconoclast.Infrastructure.Demo;
using Iconoclast.Infrastructure.Persistence;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class ContactImportTests
{
    [Fact]
    public void Reads_our_own_export_back()
    {
        var exported = MessageExport.ToVCard(
        [
            new PhoneContact("Anna; Nowak, Jr", "+48 600 100 200", "1"),
            new PhoneContact("Anna; Nowak, Jr", "601 300 400", "1")
        ]);

        var read = ContactImport.ReadVCard(exported);

        Assert.Equal(2, read.Count);
        Assert.All(read, c => Assert.Equal("Anna; Nowak, Jr", c.Name));
        Assert.Equal(["+48 600 100 200", "601 300 400"], read.Select(c => c.Number));
    }

    [Fact]
    public void Reads_a_phone_written_vcard_2_1_with_quoted_printable_and_folded_lines()
    {
        const string card = "BEGIN:VCARD\r\nVERSION:2.1\r\n"
            + "N;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:=C5=81ukasz;Zi=C4=99ba=\r\n;;;\r\n"
            + "FN;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:=C5=81ukasz Zi=C4=99ba\r\n"
            + "TEL;CELL;PREF:+48 500\r\n 600 700\r\n"
            + "END:VCARD\r\n"
            + "BEGIN:VCARD\r\nVERSION:4.0\r\nN:Kowal;Ewa;;;\r\nTEL;VALUE=uri:tel:+48-501-000-000\r\nEND:VCARD\r\n"
            + "BEGIN:VCARD\r\nVERSION:3.0\r\nFN:No number\r\nEND:VCARD\r\n";

        var read = ContactImport.ReadVCard(card);

        Assert.Equal(2, read.Count);
        Assert.Equal(("Łukasz Zięba", "+48 500600 700"), (read[0].Name, read[0].Number));
        Assert.Equal(("Ewa Kowal", "+48-501-000-000"), (read[1].Name, read[1].Number));
    }

    [Fact]
    public void Skips_people_whose_number_the_target_already_has_in_any_format()
    {
        IReadOnlyList<PhoneContact> source =
        [
            new("Anna", "+48 600 100 200", "1"),
            new("Bartek", "700 800 900", "2"),
            new("Bartek", "+48 701 000 000", "2")
        ];
        IReadOnlyList<PhoneContact> target = [new("Ania (work)", "600100200", "9")];

        var missing = ContactImport.MissingOn(source, target);

        var bartek = Assert.Single(missing);
        Assert.Equal("Bartek", bartek.Name);
        Assert.Equal(2, bartek.Numbers.Count);
        Assert.Equal("Ania (work)", ContactImport.OwnerOf(target, "+48 600-100-200"));
    }

    [Fact]
    public async Task Added_contacts_are_one_history_entry_that_undo_removes()
    {
        var db = Path.Combine(Path.GetTempPath(), $"iconoclast-contacts-{Guid.NewGuid():N}.db");
        try
        {
            var manager = new DeviceManager(new DemoDeviceService(), new SqliteChangeLog(db),
                new EmbeddedPackageCatalog(), new LocalApkInspector());
            var before = (await manager.GetContactsAsync("demo-1"))!.Count;

            var record = await manager.AddContactsAsync("demo-1",
                [new NewContact("Test One", ["+48 600 000 001"]), new NewContact("Test Two", ["+48 600 000 002", "601 000 002"])]);

            Assert.True(record.Succeeded);
            Assert.Equal("2 contacts", record.PackageName);
            Assert.Equal(before + 3, (await manager.GetContactsAsync("demo-1"))!.Count);

            await manager.UndoAsync(record.DeviceSerial, record);
            Assert.Equal(before, (await manager.GetContactsAsync("demo-1"))!.Count);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(db);
        }
    }
}
