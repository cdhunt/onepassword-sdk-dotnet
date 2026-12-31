using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;

namespace OnePassword.Desktop.Tests;

public class ClientTests
{
    private const string ItemJson = """{"id":"i1","title":"T","category":"Login","vaultId":"v1","version":3,"future":{"x":[1]},"fields":[{"id":"password","title":"password","fieldType":"Concealed","value":"old","unknown":7},{"id":"c","title":"c","fieldType":"Totp","value":"s","details":{"type":"Otp","content":{"code":"012345"}}}],"createdAt":"2024-01-02T03:04:05.123456789Z"}""";

    // Records the requests, and answers with the next response
    private sealed class FakeTransport : ITransport
    {
        public readonly Queue<(bool Success, string Text)> Responses = new();
        public readonly List<(string Kind, string Account, string Payload)> Requests = new();
        public readonly List<byte[]> Buffers = new();
        public bool Base64;

        public byte[] Send(byte[] message)
        {
            var request = (Dictionary<string, object?>)Json.Parse(Encoding.UTF8.GetString(message))!;
            Requests.Add(((string)request["kind"]!, (string)request["account_name"]!, Encoding.UTF8.GetString(Convert.FromBase64String((string)request["payload"]!))));
            Buffers.Add(message);
            var (success, text) = Responses.Dequeue();
            var bytes = Encoding.UTF8.GetBytes(text);
            object payload = Base64 ? Convert.ToBase64String(bytes) : bytes.Select(value => (int)value).ToArray();
            return Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object?> { ["success"] = success, ["payload"] = payload }));
        }
    }

    private readonly FakeTransport transport = new();

    private OnePasswordClient Connect(params (bool, string)[] responses)
    {
        transport.Responses.Enqueue((true, "18446744073709551615"));
        foreach (var response in responses) transport.Responses.Enqueue(response);
        return new OnePasswordClient("Account", "Test", "1.0", transport);
    }

    [Fact]
    public void Connects_with_honest_information_about_the_program()
    {
        Connect();
        var (kind, account, payload) = transport.Requests.Single();
        Assert.Equal("init_client", kind);
        Assert.Equal("Account", account);
        Assert.Contains("\"programmingLanguage\":\".NET\"", payload);
        Assert.Contains("\"integrationName\":\"Test\"", payload);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reads_both_encodings_of_a_response(bool base64)
    {
        transport.Base64 = base64;
        var vault = Connect((true, """[{"id":"v1","title":"K\u00fcche","activeItemCount":2}]""")).ListVaults().Single();
        Assert.Equal(("v1", "K\u00fcche", 2L), (vault.Id, vault.Title, vault.ActiveItemCount));
        Assert.Equal("""{"invocation":{"clientId":18446744073709551615,"parameters":{"name":"VaultsList","parameters":{"params":null}}}}""", transport.Requests[1].Payload);
    }

    [Fact]
    public void Reads_an_item()
    {
        var item = Connect((true, ItemJson)).GetItem("v1", "i1");
        Assert.Equal("old", item.GetField("password")!.Value);
        Assert.Equal("012345", item.GetField("c")!.OneTimePassword);
        Assert.Null(item.GetField("username"));
        Assert.Equal(new DateTime(2024, 1, 2, 3, 4, 5), item.CreatedAt.UtcDateTime.AddTicks(-(item.CreatedAt.Ticks % TimeSpan.TicksPerSecond)));
        Assert.Contains("\"vault_id\":\"v1\",\"item_id\":\"i1\"", transport.Requests[1].Payload);
    }

    [Fact]
    public void Update_changes_only_the_field_and_keeps_unknown_data()
    {
        var client = Connect((true, ItemJson), (true, ItemJson));
        var item = client.GetItem("v1", "i1");
        item.SetField("password", "n\"ew");
        client.UpdateItem(item);
        Assert.Contains("\"parameters\":{\"item\":" + ItemJson.Replace("\"old\"", "\"n\\\"ew\"") + "}", transport.Requests[2].Payload);
    }

    [Fact]
    public void Adds_a_field_that_the_item_does_not_have()
    {
        var item = Connect((true, ItemJson)).GetItem("v1", "i1");
        item.SetField("username", "me");
        Assert.Equal("me", item.GetField("username")!.Value);
        Assert.Equal(3, item.Fields.Count);
    }

    [Fact]
    public void Creates_an_item_with_the_sections_of_its_fields()
    {
        Connect((true, ItemJson)).CreateItem("v1", ItemCategory.Login, "T", new ItemField("username", "me"), new ItemField("a", "1", sectionId: "s"), new ItemField("b", "2", sectionId: "s"));
        Assert.Contains("\"sections\":[{\"id\":\"s\",\"title\":\"s\"}]", transport.Requests[1].Payload);
        Assert.DoesNotContain("\"sectionId\":null", transport.Requests[1].Payload);
    }

    [Fact]
    public void Creates_an_item_with_notes_tags_and_websites()
    {
        var item = new NewItem(ItemCategory.Login, "T") { Notes = "one\ntwo", Tags = { "a", "b" }, Urls = { "https://a.example" } };
        Connect((true, ItemJson)).CreateItem("v1", item);
        Assert.Contains("""
            "notes":"one\u000atwo","tags":["a","b"],"websites":[{"url":"https://a.example","label":"website","autofillBehavior":"AnywhereOnWebsite"}]
            """, transport.Requests[1].Payload);
    }

    [Fact]
    public void Leaves_out_notes_tags_and_websites_that_a_new_item_does_not_have()
    {
        Connect((true, ItemJson)).CreateItem("v1", new NewItem(ItemCategory.Login, "T"));
        Assert.DoesNotContain("notes", transport.Requests[1].Payload);
        Assert.DoesNotContain("tags", transport.Requests[1].Payload);
        Assert.DoesNotContain("websites", transport.Requests[1].Payload);
    }

    [Fact]
    public void Changes_notes_and_tags()
    {
        var client = Connect((true, ItemJson), (true, ItemJson));
        var item = client.GetItem("v1", "i1");
        Assert.Equal("", item.Notes);
        item.Notes = "new";
        item.SetTags("a", "b");
        item.SetTags("c");
        Assert.Equal(new[] { "c" }, item.Tags);
        client.UpdateItem(item);
        Assert.Contains("""
            "notes":"new","tags":["c"]
            """, transport.Requests[2].Payload);
    }

    [Fact]
    public void Keeps_the_settings_of_a_website_that_stays()
    {
        const string site = """{"url":"https://a.example","label":"sign-in","autofillBehavior":"Never"}""";
        var client = Connect((true, """{"id":"i1","websites":[""" + site + "]}"), (true, ItemJson));
        var item = client.GetItem("v1", "i1");
        item.SetUrls("https://b.example", "https://a.example");
        Assert.Equal(new[] { "https://b.example", "https://a.example" }, item.Urls);
        client.UpdateItem(item);
        Assert.Contains("\"autofillBehavior\":\"AnywhereOnWebsite\"}," + site + "]", transport.Requests[2].Payload);
    }

    [Fact]
    public void Adds_a_section_only_once()
    {
        var client = Connect((true, ItemJson), (true, ItemJson));
        var item = client.GetItem("v1", "i1");
        item.AddField(new ItemField("a", "1", sectionId: "s"));
        item.AddField(new ItemField("b", "2", sectionId: "s"));
        Assert.Equal("2", item.GetField("b")!.Value);
        client.UpdateItem(item);
        Assert.Contains("\"sections\":[{\"id\":\"s\",\"title\":\"s\"}]", transport.Requests[2].Payload);
    }

    [Theory]
    [InlineData(false, "\"archived\":false")]
    [InlineData(true, "\"archived\":true")]
    public void Lists_archived_items_only_on_request(bool archived, string expected)
    {
        Connect((true, "[]")).ListItems("v1", archived);
        Assert.Contains(expected, transport.Requests[1].Payload);
    }

    [Theory]
    [InlineData("""{"name":"DesktopSessionExpired","message":"m"}""")]
    [InlineData("""{"name":"Other","message":"invalid client id"}""")]
    [InlineData("invalid client id")]
    public void Connects_again_if_the_session_ended(string error)
    {
        var client = Connect((false, error), (true, "7"), (true, "[]"));
        Assert.Empty(client.ListVaults());
        Assert.Equal(new[] { "init_client", "invoke", "init_client", "invoke" }, transport.Requests.Select(request => request.Kind));
        Assert.Contains("\"clientId\":7", transport.Requests[3].Payload);
    }

    [Fact]
    public void Sends_a_change_again_unchanged_after_connecting_again()
    {
        var client = Connect((true, ItemJson), (false, "invalid client id"), (true, "7"), (true, ItemJson));
        client.UpdateItem(client.GetItem("v1", "i1"));
        Assert.Equal(transport.Requests[2].Payload.Replace("18446744073709551615", "7"), transport.Requests[4].Payload);
    }

    [Fact]
    public void Does_not_connect_again_after_another_error()
    {
        var client = Connect((false, "Denied authorization"));
        Assert.Throws<OnePasswordException>(() => client.ListVaults());
        Assert.Equal(2, transport.Requests.Count);
    }

    [Fact]
    public void Does_not_try_again_forever()
    {
        const string expired = """{"name":"DesktopSessionExpired","message":"m"}""";
        var client = Connect((false, expired), (true, "7"), (false, expired));
        Assert.Equal("DesktopSessionExpired", Assert.Throws<OnePasswordException>(() => client.ListVaults()).ErrorName);
    }

    [Theory]
    [InlineData("""{"name":"RateLimitExceeded","message":"slow down"}""", "slow down", "RateLimitExceeded")]
    [InlineData("plain text", "plain text", null)]
    public void Reports_errors(string payload, string message, string? name)
    {
        var client = Connect((false, payload));
        var error = Assert.Throws<OnePasswordException>(() => client.DeleteItem("v1", "i1"));
        Assert.Equal((message, name), (error.Message, error.ErrorName));
    }

    [Fact]
    public void Clears_the_sent_message()
    {
        Connect((true, ItemJson)).CreateItem("v1", ItemCategory.Password, "T", new ItemField("password", "secret"));
        Assert.All(transport.Buffers, buffer => Assert.All(buffer, value => Assert.Equal(0, value)));
    }

    [Fact]
    public void Dispose_ends_the_session_once()
    {
        var client = Connect((true, ""));
        client.Dispose();
        client.Dispose();
        Assert.Equal("release_client", transport.Requests[1].Kind);
        Assert.Equal("18446744073709551615", transport.Requests[1].Payload);
        Assert.Equal(2, transport.Requests.Count);
        Assert.Throws<ObjectDisposedException>(() => client.ListVaults());
    }

    [Theory]
    [InlineData(-2, false)]
    [InlineData(-3, true)]
    public void Explains_that_the_app_is_not_running(int code, bool isMac) =>
        Assert.Contains("Integrate with other apps", DesktopTransport.GetErrorMessage(code, isMac));
}
