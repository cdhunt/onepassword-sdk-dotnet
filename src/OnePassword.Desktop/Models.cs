using System;
using System.Collections.Generic;
using System.Linq;

namespace OnePassword.Desktop;

/// <summary>A vault, without its items.</summary>
public sealed class Vault : JsonObject
{
    internal Vault(Dictionary<string, object?> data) : base(data) { }

    /// <summary>The ID of the vault.</summary>
    public string Id => GetString("id");

    /// <summary>The name of the vault.</summary>
    public string Title => GetString("title");

    /// <summary>The number of items that are not archived.</summary>
    public long ActiveItemCount => GetNumber("activeItemCount");

    /// <inheritdoc/>
    public override string ToString() => Title;
}

/// <summary>An item in a list, without its fields.</summary>
public class ItemOverview : JsonObject
{
    internal ItemOverview(Dictionary<string, object?> data) : base(data) { }

    /// <summary>The ID of the item.</summary>
    public string Id => GetString("id");

    /// <summary>The name of the item. Several items can have the same name.</summary>
    public string Title
    {
        get => GetString("title");
        set => Data["title"] = value;
    }

    /// <summary>The category, such as Login. See <see cref="ItemCategory"/>.</summary>
    public string Category => GetString("category");

    /// <summary>The ID of the vault that has the item.</summary>
    public string VaultId => GetString("vaultId");

    /// <summary>The tags.</summary>
    public IReadOnlyList<string> Tags => GetList("tags").OfType<string>().ToList();

    /// <summary>The addresses of the websites.</summary>
    public IReadOnlyList<string> Urls =>
        GetList("websites").OfType<Dictionary<string, object?>>().Select(site => site.TryGetValue("url", out var url) ? url as string ?? "" : "").ToList();

    /// <summary>The time when the item was created.</summary>
    public DateTimeOffset CreatedAt => GetDate("createdAt");

    /// <summary>The time of the last change.</summary>
    public DateTimeOffset UpdatedAt => GetDate("updatedAt");

    /// <summary>Whether the item is in the archive.</summary>
    public bool IsArchived => GetString("state") == "archived";

    /// <inheritdoc/>
    public override string ToString() => Title;
}

/// <summary>An item with its fields.</summary>
public sealed class Item : ItemOverview
{
    internal Item(Dictionary<string, object?> data) : base(data) { }

    /// <summary>The version. It increases with each change.</summary>
    public long Version => GetNumber("version");

    /// <summary>The notes, or an empty string.</summary>
    public string Notes
    {
        get => GetString("notes");
        set => Data["notes"] = value;
    }

    /// <summary>Replaces all tags. Without tags, it removes them.</summary>
    public void SetTags(params string[] tags) => Data["tags"] = tags.Cast<object?>().ToList();

    /// <summary>Replaces the addresses of the websites. An address that the item already has keeps its settings.</summary>
    public void SetUrls(params string[] urls)
    {
        var existing = GetList("websites").OfType<Dictionary<string, object?>>().ToList();
        Data["websites"] = urls.Select(url =>
            (object?)(existing.FirstOrDefault(site => site.TryGetValue("url", out var value) && value as string == url) ?? NewWebsite(url))).ToList();
    }

    internal static Dictionary<string, object?> NewWebsite(string url) =>
        new() { ["url"] = url, ["label"] = "website", ["autofillBehavior"] = "AnywhereOnWebsite" };

    /// <summary>The fields. Change a value and call UpdateItem to store it.</summary>
    public IReadOnlyList<ItemField> Fields => GetList("fields").OfType<Dictionary<string, object?>>().Select(data => new ItemField(data)).ToList();

    /// <summary>Returns the field with this ID, such as username or password, or null.</summary>
    public ItemField? GetField(string id) => Fields.FirstOrDefault(field => field.Id == id);

    /// <summary>Sets the value of a field, and adds the field if the item does not have it.</summary>
    public void SetField(string id, string value, string fieldType = ItemFieldType.Text)
    {
        var field = GetField(id);
        if (field != null) field.Value = value;
        else GetList("fields").Add(new ItemField(id, value, fieldType).Data);
    }

    /// <summary>Adds a field, and its section if the item does not have it.</summary>
    public void AddField(ItemField field)
    {
        var id = field.SectionId;
        var sections = GetList("sections");
        if (id.Length > 0 && !sections.OfType<Dictionary<string, object?>>().Any(section => section.TryGetValue("id", out var value) && value as string == id))
            sections.Add(new Dictionary<string, object?> { ["id"] = id, ["title"] = id });
        GetList("fields").Add(field.Data);
    }
}

/// <summary>The content of an item that does not exist yet.</summary>
public sealed class NewItem
{
    /// <summary>Starts an item.</summary>
    /// <param name="category">The category, such as <see cref="ItemCategory.Login"/>.</param>
    /// <param name="title">The name of the item.</param>
    public NewItem(string category, string title)
    {
        Category = category;
        Title = title;
    }

    /// <summary>The category, such as Login. See <see cref="ItemCategory"/>.</summary>
    public string Category { get; }

    /// <summary>The name of the item.</summary>
    public string Title { get; }

    /// <summary>The notes.</summary>
    public string? Notes { get; set; }

    /// <summary>The tags.</summary>
    public IList<string> Tags { get; } = new List<string>();

    /// <summary>The addresses of the websites. 1Password uses them for logins and passwords.</summary>
    public IList<string> Urls { get; } = new List<string>();

    /// <summary>The fields.</summary>
    public IList<ItemField> Fields { get; } = new List<ItemField>();

    /// <inheritdoc/>
    public override string ToString() => Title;
}

/// <summary>A field of an item.</summary>
public sealed class ItemField : JsonObject
{
    internal ItemField(Dictionary<string, object?> data) : base(data) { }

    /// <summary>Creates a field. Fields other than username and password need a section.</summary>
    public ItemField(string id, string value, string fieldType = ItemFieldType.Text, string? sectionId = null)
        : base(new Dictionary<string, object?> { ["id"] = id, ["title"] = id, ["fieldType"] = fieldType, ["value"] = value })
    {
        if (sectionId != null) Data["sectionId"] = sectionId;
    }

    /// <summary>The ID of the field.</summary>
    public string Id => GetString("id");

    /// <summary>The label of the field.</summary>
    public string Title
    {
        get => GetString("title");
        set => Data["title"] = value;
    }

    /// <summary>The ID of the section, or an empty string.</summary>
    public string SectionId => GetString("sectionId");

    /// <summary>The type, such as Concealed. See <see cref="ItemFieldType"/>.</summary>
    public string FieldType => GetString("fieldType");

    /// <summary>The value. This can be a secret.</summary>
    public string Value
    {
        get => GetString("value");
        set => Data["value"] = value;
    }

    /// <summary>The current one-time password, or null if the field has none.</summary>
    public string? OneTimePassword =>
        FieldType == ItemFieldType.Totp && Data.TryGetValue("details", out var details) && details is Dictionary<string, object?> map
        && map.TryGetValue("content", out var content) && content is Dictionary<string, object?> values
        && values.TryGetValue("code", out var code) ? code as string : null;

    /// <summary>Returns the label, never the value.</summary>
    public override string ToString() => Title;
}

/// <summary>Common categories of items.</summary>
public static class ItemCategory
{
    /// <summary>A user name and a password.</summary>
    public const string Login = "Login";

    /// <summary>A password.</summary>
    public const string Password = "Password";

    /// <summary>A note.</summary>
    public const string SecureNote = "SecureNote";
}

/// <summary>Common types of fields.</summary>
public static class ItemFieldType
{
    /// <summary>Visible text.</summary>
    public const string Text = "Text";

    /// <summary>A hidden value, such as a password.</summary>
    public const string Concealed = "Concealed";

    /// <summary>The otpauth address or secret of a one-time password.</summary>
    public const string Totp = "Totp";
}
