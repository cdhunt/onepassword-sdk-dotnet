using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace OnePassword.Desktop;

/// <summary>Reads and changes items in 1Password. The desktop app asks the user to allow the access.</summary>
/// <remarks>All methods wait for the app, also while it shows a prompt. The client can be used from several threads.</remarks>
public sealed class OnePasswordClient : IDisposable
{
    // The version of onepassword-sdk-go that this protocol comes from
    private const string SdkVersion = "0050001";

    // The limit of onepassword-sdk-go
    private const int MaxMessageLength = 50 * 1024 * 1024;

    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly object sync = new();
    private readonly ITransport transport;
    private readonly string account;
    private readonly string configuration;
    private object? clientId;
    private bool disposed;

    /// <summary>Connects to the desktop app.</summary>
    /// <param name="account">The name of the account, as the sidebar of the app shows it, or the ID of the account.</param>
    /// <param name="integrationName">The name of your program. The app can show it to the user.</param>
    /// <param name="integrationVersion">The version of your program.</param>
    /// <exception cref="DesktopAppException">The app cannot be reached.</exception>
    public OnePasswordClient(string account, string integrationName, string integrationVersion)
        : this(account, integrationName, integrationVersion, null) { }

    internal OnePasswordClient(string account, string integrationName, string integrationVersion, ITransport? transport)
    {
        if (string.IsNullOrEmpty(account)) throw new ArgumentException("The account is missing.", nameof(account));
        this.transport = transport ?? DesktopTransport.Instance;
        this.account = account;
        configuration = Json.Write(new Dictionary<string, object?>
        {
            ["serviceAccountToken"] = "",
            ["programmingLanguage"] = ".NET",
            ["sdkVersion"] = SdkVersion,
            ["integrationName"] = integrationName,
            ["integrationVersion"] = integrationVersion,
            ["requestLibraryName"] = "none",
            ["requestLibraryVersion"] = "0.0.0",
            ["os"] = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "windows" : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "darwin" : "linux",
            ["osVersion"] = "0.0.0",
            ["architecture"] = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "amd64",
                Architecture.X86 => "386",
                var other => other.ToString().ToLowerInvariant(),
            },
            ["account_name"] = account,
        });
        Connect();
    }

    /// <summary>Lists the vaults of the account.</summary>
    public IReadOnlyList<Vault> ListVaults() =>
        ToList(Invoke("VaultsList", new() { ["params"] = null })).Select(vault => new Vault(vault)).ToList();

    /// <summary>Lists the items of a vault, without their fields.</summary>
    public IReadOnlyList<ItemOverview> ListItems(string vaultId, bool includeArchived = false)
    {
        var filter = new Dictionary<string, object?>
        {
            ["type"] = "ByState",
            ["content"] = new Dictionary<string, object?> { ["active"] = true, ["archived"] = includeArchived },
        };
        return ToList(Invoke("ItemsList", new() { ["vault_id"] = vaultId, ["filters"] = new[] { filter } }))
            .Select(item => new ItemOverview(item)).ToList();
    }

    /// <summary>Gets an item with its fields.</summary>
    public Item GetItem(string vaultId, string itemId) => ToItem(Invoke("ItemsGet", Target(vaultId, itemId)));

    /// <summary>Creates an item.</summary>
    /// <param name="vaultId">The ID of the vault.</param>
    /// <param name="category">The category, such as <see cref="ItemCategory.Login"/>.</param>
    /// <param name="title">The name of the item.</param>
    /// <param name="fields">The fields. The section of a field is created if it has one.</param>
    public Item CreateItem(string vaultId, string category, string title, params ItemField[] fields)
    {
        var item = new NewItem(category, title);
        foreach (var field in fields) item.Fields.Add(field);
        return CreateItem(vaultId, item);
    }

    /// <summary>Creates an item that can also have notes, tags and websites.</summary>
    /// <param name="vaultId">The ID of the vault.</param>
    /// <param name="item">The content of the item. The section of a field is created if it has one.</param>
    public Item CreateItem(string vaultId, NewItem item)
    {
        var sections = item.Fields.Where(field => field.Data.ContainsKey("sectionId")).Select(field => field.SectionId).Distinct()
            .Select(id => new Dictionary<string, object?> { ["id"] = id, ["title"] = id });
        var parameters = new Dictionary<string, object?>
        {
            ["vaultId"] = vaultId,
            ["category"] = item.Category,
            ["title"] = item.Title,
            ["fields"] = item.Fields.Select(field => field.Data),
            ["sections"] = sections,
        };
        // Like the Go SDK, leave out what the item does not have
        if (!string.IsNullOrEmpty(item.Notes)) parameters["notes"] = item.Notes;
        if (item.Tags.Count > 0) parameters["tags"] = item.Tags;
        if (item.Urls.Count > 0) parameters["websites"] = item.Urls.Select(Item.NewWebsite);
        return ToItem(Invoke("ItemsCreate", new() { ["params"] = parameters }));
    }

    /// <summary>Stores a changed item, and returns its new version.</summary>
    /// <remarks>1Password rejects the change if the item was changed after you got it. Its SDKs do not support passkeys.</remarks>
    public Item UpdateItem(Item item) => ToItem(Invoke("ItemsPut", new() { ["item"] = item.Data }));

    /// <summary>Moves an item to the archive.</summary>
    public void ArchiveItem(string vaultId, string itemId) => Invoke("ItemsArchive", Target(vaultId, itemId));

    /// <summary>Deletes an item.</summary>
    public void DeleteItem(string vaultId, string itemId) => Invoke("ItemsDelete", Target(vaultId, itemId));

    /// <summary>Ends the session of this client in the app.</summary>
    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            // The app may be closed already, and then has no session to end
            try { Send("release_client", Json.Write(clientId)); }
            catch (OnePasswordException) { }
        }
    }

    private static Dictionary<string, object?> Target(string vaultId, string itemId) => new() { ["vault_id"] = vaultId, ["item_id"] = itemId };

    private static Item ToItem(object? value) => new(JsonObject.AsObject(value));

    private static IEnumerable<Dictionary<string, object?>> ToList(object? value) =>
        (value as List<object?> ?? throw new OnePasswordException("1Password returned data in an unexpected format.")).Select(JsonObject.AsObject);

    private void Connect() => clientId = Json.Parse(Send("init_client", configuration));

    private object? Invoke(string method, Dictionary<string, object?> parameters)
    {
        lock (sync)
        {
            if (disposed) throw new ObjectDisposedException(nameof(OnePasswordClient));
            string response;
            try { response = SendInvocation(method, parameters); }
            catch (OnePasswordException error) when (IsSessionEnded(error))
            {
                // The app does not know this session, so it did not run the call. A second attempt is safe, also for a change.
                Connect();
                response = SendInvocation(method, parameters);
            }
            return response.Length == 0 ? null : Json.Parse(response);
        }
    }

    // The Go SDK checks only the name. After the app was locked, it sends this text without a name instead.
    private static bool IsSessionEnded(OnePasswordException error) =>
        error.ErrorName == "DesktopSessionExpired" || error.Message.IndexOf("invalid client id", StringComparison.OrdinalIgnoreCase) >= 0;

    private string SendInvocation(string method, Dictionary<string, object?> parameters) => Send("invoke", Json.Write(new Dictionary<string, object?>
    {
        ["invocation"] = new Dictionary<string, object?>
        {
            ["clientId"] = clientId,
            ["parameters"] = new Dictionary<string, object?> { ["name"] = method, ["parameters"] = parameters },
        },
    }));

    private string Send(string kind, string payload)
    {
        var bytes = Utf8.GetBytes(payload);
        if (bytes.Length > MaxMessageLength) throw new OnePasswordException("The message to 1Password is larger than 50 MB.");
        var message = Utf8.GetBytes(Json.Write(new Dictionary<string, object?>
        {
            ["kind"] = kind,
            ["account_name"] = account,
            ["payload"] = Convert.ToBase64String(bytes),
        }));

        byte[] response;
        try { response = transport.Send(message); }
        finally
        {
            // Both can have a secret. This does not reach the strings, which .NET cannot clear.
            Array.Clear(bytes, 0, bytes.Length);
            Array.Clear(message, 0, message.Length);
        }

        var envelope = JsonObject.AsObject(Json.Parse(Utf8.GetString(response)));
        Array.Clear(response, 0, response.Length);
        var text = DecodePayload(envelope.TryGetValue("payload", out var value) ? value : null);
        if (envelope.TryGetValue("success", out var success) && success is true) return text;
        throw ToException(text);
    }

    // The app sends the bytes as an array of numbers. The Go SDK also accepts Base64.
    private static string DecodePayload(object? payload) => payload switch
    {
        null => "",
        string base64 => Utf8.GetString(Convert.FromBase64String(base64)),
        List<object?> numbers => Utf8.GetString(numbers.Select(number => checked((byte)(long)number!)).ToArray()),
        _ => throw new OnePasswordException("1Password returned data in an unexpected format."),
    };

    private static OnePasswordException ToException(string text)
    {
        try
        {
            if (Json.Parse(text) is Dictionary<string, object?> error)
                return new OnePasswordException(error.TryGetValue("message", out var message) && message is string reason ? reason : "1Password reported an unknown error.",
                    error.TryGetValue("name", out var name) ? name as string : null);
        }
        catch (FormatException) { }
        return new OnePasswordException(text);
    }
}
