# OnePassword.Desktop

An unofficial .NET client for [1Password](https://1password.com/). It signs in with the 1Password desktop app, so your program never sees the account password. 1Password does not make or support this project.

It uses the same protocol as the official [onepassword-sdk-go](https://github.com/1Password/onepassword-sdk-go), which is also at an early version. An update of the app can break it.

## Requirements

- Version 8 of the 1Password desktop app, running, with **Settings > Developer > Integrate with other apps** turned on.
- .NET Framework 4.7.2 or later, or a current version of .NET. The library has no dependencies, and also works in Windows PowerShell 5.1.

It is tested on Windows. The code for Linux and macOS is not tested yet.

## Use it

```csharp
using OnePassword.Desktop;

// The name of the account, as the sidebar of the app shows it, or its ID
using var client = new OnePasswordClient("My Account", "My Program", "1.0.0");
var vault = client.ListVaults().Single(v => v.Title == "Private");

var item = client.CreateItem(vault.Id, ItemCategory.Login, "Example",
    new ItemField("username", "me"),
    new ItemField("password", "secret", ItemFieldType.Concealed));

item.SetField("password", "changed", ItemFieldType.Concealed);
client.UpdateItem(item);
client.ArchiveItem(vault.Id, item.Id);
```

An item can also have notes, tags, websites and custom fields. A custom field needs a section:

```csharp
var item = client.CreateItem(vault.Id, new NewItem(ItemCategory.Login, "Server")
{
    Notes = "Main server",
    Tags = { "work" },
    Urls = { "https://example.org" },
    Fields = { new ItemField("Host", "db01", sectionId: "Details") },
});

item.Notes = "Old server";
item.SetTags("work", "old");         // replaces all tags
item.SetUrls("https://example.com"); // replaces all websites
item.AddField(new ItemField("Port", "5432", sectionId: "Details"));
client.UpdateItem(item);
```

- The app asks the user to allow each program. The methods wait for the answer.
- Locking the app ends the session. The next call connects again, and the app can ask again.
- Open one client at a time. The app can deny a request while it shows a prompt for another one.
- `OnePasswordException` has the reason if 1Password rejects a call. `DesktopAppException` means that the app cannot be reached.
- `UpdateItem` sends back all data that it got, also data that this library does not know.

> [!WARNING]
> The 1Password SDKs do not support passkeys, and it is not known what `UpdateItem` does to an item that has one. Do not update such items.

Not included: service accounts, files, sharing, groups and environments.

## Build

```powershell
dotnet test
```

This needs the .NET 10 SDK. The integration tests create and delete an item in a real vault. They are skipped unless you set these variables. Run one framework at a time, because each run needs its own approval:

```powershell
$env:OP_TEST_VAULT = 'DevTest'
$env:OP_TEST_ACCOUNT_NAME = 'My Account'
dotnet test -f net10.0 test/OnePassword.Desktop.Tests
dotnet test -f net48 test/OnePassword.Desktop.Tests
```

## Release

1. Change `Version` in `src/OnePassword.Desktop/OnePassword.Desktop.csproj`, and push it to `main`.
2. Publish a GitHub release with the tag `v` and the same version, for example `v0.1.0`.

The `publish.yml` workflow tests the package and pushes it to nuget.org. It uses [trusted publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing), so there is no API key to store.

## License

[MIT](LICENSE). The [1Password API Terms of Service](https://1password.com/legal/api-sdk-terms-of-service) apply to the use of 1Password.
