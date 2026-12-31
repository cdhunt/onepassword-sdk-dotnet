using System;
using System.Linq;
using System.Reflection;
using Xunit;

namespace OnePassword.Desktop.Tests;

/// <summary>
/// Uses the desktop app and a real vault. Skipped unless both variables are set:
///   OP_TEST_VAULT           Name or ID of a vault that is only for tests
///   OP_TEST_ACCOUNT_NAME    Name of the account in the app, or its ID
/// The test deletes only the item that it creates.
/// </summary>
public class IntegrationTests
{
    private static readonly string? VaultName = Environment.GetEnvironmentVariable("OP_TEST_VAULT");
    private static readonly string? Account = Environment.GetEnvironmentVariable("OP_TEST_ACCOUNT_NAME");

    private sealed class IntegrationFactAttribute : FactAttribute
    {
        public IntegrationFactAttribute()
        {
            if (string.IsNullOrEmpty(VaultName) || string.IsNullOrEmpty(Account)) Skip = "Set OP_TEST_VAULT and OP_TEST_ACCOUNT_NAME.";
        }
    }

    [IntegrationFact]
    public void Creates_reads_changes_archives_and_deletes_an_item()
    {
        const string secret = "q\"uo\\te p\u00e4ss \u4e2d \U0001F511";
        using var client = new OnePasswordClient(Account!, "OnePassword.Desktop tests", "0.1.0");
        var vault = client.ListVaults().Single(candidate => candidate.Title == VaultName || candidate.Id == VaultName);
        var item = client.CreateItem(vault.Id, ItemCategory.Login, "sdk test " + Guid.NewGuid().ToString("n"),
            new ItemField("username", "me"),
            new ItemField("password", secret, ItemFieldType.Concealed),
            new ItemField("code", "otpauth://totp/t:me?secret=JBSWY3DPEHPK3PXP&issuer=t", ItemFieldType.Totp, "extra"));
        try
        {
            var read = client.GetItem(vault.Id, item.Id);
            Assert.Equal(secret, read.GetField("password")!.Value);
            Assert.Matches("^[0-9]{6}$", read.Fields.Single(field => field.FieldType == ItemFieldType.Totp).OneTimePassword);
            Assert.True(read.CreatedAt > DateTimeOffset.UtcNow.AddMinutes(-10));

            read.SetField("password", "changed");
            var changed = client.UpdateItem(read);
            Assert.True(changed.Version > read.Version);
            var again = client.GetItem(vault.Id, item.Id);
            Assert.Equal("changed", again.GetField("password")!.Value);
            Assert.Equal("me", again.GetField("username")!.Value);
            Assert.Contains(again.Fields, field => field.OneTimePassword != null);

            Assert.Contains(client.ListItems(vault.Id), overview => overview.Id == item.Id);
            client.ArchiveItem(vault.Id, item.Id);
            Assert.DoesNotContain(client.ListItems(vault.Id), overview => overview.Id == item.Id);
            Assert.True(client.ListItems(vault.Id, includeArchived: true).Single(overview => overview.Id == item.Id).IsArchived);
        }
        finally { client.DeleteItem(vault.Id, item.Id); }
        Assert.DoesNotContain(client.ListItems(vault.Id, includeArchived: true), overview => overview.Id == item.Id);
    }

    [IntegrationFact]
    public void Stores_and_changes_notes_tags_websites_and_text_fields()
    {
        using var client = new OnePasswordClient(Account!, "OnePassword.Desktop tests", "0.1.0");
        var vault = client.ListVaults().Single(candidate => candidate.Title == VaultName || candidate.Id == VaultName);
        foreach (var category in new[] { ItemCategory.Login, ItemCategory.Password })
        {
            var item = client.CreateItem(vault.Id, new NewItem(category, "sdk test " + Guid.NewGuid().ToString("n"))
            {
                Notes = "one\ntwo",
                Tags = { "work", "db" },
                Urls = { "https://one.example", "https://two.example" },
                Fields = { new ItemField("password", "secret", ItemFieldType.Concealed), new ItemField("Host", "db01", sectionId: "details") },
            });
            try
            {
                var read = client.GetItem(vault.Id, item.Id);
                Assert.Equal("one\ntwo", read.Notes);
                Assert.Equal(new[] { "db", "work" }, read.Tags.OrderBy(tag => tag));
                Assert.Equal(new[] { "https://one.example", "https://two.example" }, read.Urls);
                Assert.Equal("db01", read.Fields.Single(field => field.Title == "Host").Value);

                read.Notes = "changed";
                read.SetTags("new");
                read.SetUrls("https://two.example");
                read.AddField(new ItemField("Port", "5432", sectionId: "more"));
                client.UpdateItem(read);
                var changed = client.GetItem(vault.Id, item.Id);
                Assert.Equal("changed", changed.Notes);
                Assert.Equal(new[] { "new" }, changed.Tags);
                Assert.Equal(new[] { "https://two.example" }, changed.Urls);
                Assert.Equal("5432", changed.Fields.Single(field => field.Title == "Port").Value);
                Assert.Equal("secret", changed.GetField("password")!.Value);

                changed.Notes = "";
                changed.SetTags();
                changed.SetUrls();
                client.UpdateItem(changed);
                var empty = client.GetItem(vault.Id, item.Id);
                Assert.Equal("", empty.Notes);
                Assert.Empty(empty.Tags);
                Assert.Empty(empty.Urls);
            }
            finally { client.DeleteItem(vault.Id, item.Id); }
        }
    }

    [IntegrationFact]
    public void Connects_again_if_the_app_does_not_know_the_session()
    {
        using var client = new OnePasswordClient(Account!, "OnePassword.Desktop tests", "0.1.0");
        // Locking the app has the same effect, but a test cannot do that
        var session = typeof(OnePasswordClient).GetField("clientId", BindingFlags.Instance | BindingFlags.NonPublic)!;
        const long unknown = 123456789;
        session.SetValue(client, unknown);
        Assert.NotEmpty(client.ListVaults());
        Assert.NotEqual<object?>(unknown, session.GetValue(client));
    }

    [IntegrationFact]
    public void Reports_an_item_that_does_not_exist()
    {
        using var client = new OnePasswordClient(Account!, "OnePassword.Desktop tests", "0.1.0");
        var vault = client.ListVaults().Single(candidate => candidate.Title == VaultName || candidate.Id == VaultName);
        Assert.NotEmpty(Assert.Throws<OnePasswordException>(() => client.GetItem(vault.Id, "aaaaaaaaaaaaaaaaaaaaaaaaaa")).Message);
    }
}
