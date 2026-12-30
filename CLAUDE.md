# CLAUDE.md

An unofficial .NET client that uses 1Password through its desktop app. User documentation is in `README.md`; this file covers what you need to change the code.

## Commands

```powershell
dotnet test                                              # .NET 10 and .NET Framework 4.8, without 1Password
dotnet test -f net48 test/OnePassword.Desktop.Tests      # one framework, needed for the integration tests
```

## How it works

`OnePasswordClient` writes a request as JSON, and `DesktopTransport` gives it to a library that the app installs. The payload is Base64 in a request, and an array of numbers in a response. The reference is `internal/shared_lib_core*.go` in onepassword-sdk-go; method names and parameters are in `items.go` and `vaults.go` there.

Things that are easy to break:

- **No packages.** The library must load in Windows PowerShell 5.1, where dependencies such as System.Text.Json cause conflicts. `Json.cs` replaces them.
- **Unknown data.** `UpdateItem` replaces the whole item. Models are views of the original JSON, so never copy an item property by property.
- **Secrets.** Do not put values in `ToString` or in messages of exceptions.
- **Ended sessions.** After a lock, the app sends the text `invalid client id` instead of the error name that the Go SDK checks. `IsSessionEnded` knows both.
- **Honest identification.** The client says that it is .NET. Do not send the name of an official SDK.
- **Free the response** with the function of the library, and with the capacity that it returned.

## Conventions

- Write comments, help, errors and documentation in short, plain sentences.
- Tests are named for the behavior. The integration tests delete only the item that they create.
