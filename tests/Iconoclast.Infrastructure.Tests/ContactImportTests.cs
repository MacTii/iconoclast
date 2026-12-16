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
            new PhoneContact("Anna; Nowak, Jr", "+44 7700 900200", "1"),
            new PhoneContact("Anna; Nowak, Jr", "07700 900400", "1")
        ]);

        var read = ContactImport.ReadVCard(exported);

        Assert.Equal(2, read.Count);
        Assert.All(read, c => Assert.Equal("Anna; Nowak, Jr", c.Name));
        Assert.Equal(["+44 7700 900200", "07700 900400"], read.Select(c => c.Number));
    }

    [Fact]
    public void Reads_a_phone_written_vcard_2_1_with_quoted_printable_and_folded_lines()
    {
        const string card = "BEGIN:VCARD\r\nVERSION:2.1\r\n"
            + "N;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:=C5=81ukasz;Zi=C4=99ba=\r\n;;;\r\n"
            + "FN;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:=C5=81ukasz Zi=C4=99ba\r\n"
            + "TEL;CELL;PREF:+44 7700\r\n 900 701\r\n"
            + "END:VCARD\r\n"
            + "BEGIN:VCARD\r\nVERSION:4.0\r\nN:Kowal;Ewa;;;\r\nTEL;VALUE=uri:tel:+44-7700-900-702\r\nEND:VCARD\r\n"
            + "BEGIN:VCARD\r\nVERSION:3.0\r\nFN:No number\r\nEND:VCARD\r\n";

        var read = ContactImport.ReadVCard(card);

        Assert.Equal(2, read.Count);
        Assert.Equal(("Łukasz Zięba", "+44 7700900 701"), (read[0].Name, read[0].Number));
        Assert.Equal(("Ewa Kowal", "+44-7700-900-702"), (read[1].Name, read[1].Number));
    }

    [Fact]
    public void Skips_people_whose_number_the_target_already_has_in_any_format()
    {
        IReadOnlyList<PhoneContact> source =
        [
            new("Anna", "+44 7700 900200", "1"),
            new("Bartek", "07700 900800", "2"),
            new("Bartek", "+44 7700 900801", "2")
        ];
        IReadOnlyList<PhoneContact> target = [new("Ania (work)", "07700900200", "9")];

        var missing = ContactImport.MissingOn(source, target);

        var bartek = Assert.Single(missing);
        Assert.Equal("Bartek", bartek.Name);
        Assert.Equal(2, bartek.Numbers.Count);
        Assert.Equal("Ania (work)", ContactImport.OwnerOf(target, "+44 7700-900-200"));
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
                [new NewContact("Test One", ["+44 7700 900001"]), new NewContact("Test Two", ["+44 7700 900002", "07700 900003"])]);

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
