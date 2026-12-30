using System;
using System.Collections.Generic;
using System.Globalization;

namespace OnePassword.Desktop;

/// <summary>Data from 1Password. It keeps properties that this library does not know.</summary>
public abstract class JsonObject
{
    internal JsonObject(Dictionary<string, object?> data) => Data = data;

    internal Dictionary<string, object?> Data { get; }

    internal string GetString(string name) => Data.TryGetValue(name, out var value) && value is string text ? text : "";

    internal long GetNumber(string name) => Data.TryGetValue(name, out var value) && value is long number ? number : 0;

    internal DateTimeOffset GetDate(string name) =>
        DateTimeOffset.TryParse(GetString(name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : default;

    internal List<object?> GetList(string name)
    {
        if (Data.TryGetValue(name, out var value) && value is List<object?> list) return list;
        list = new List<object?>();
        Data[name] = list;
        return list;
    }

    internal static Dictionary<string, object?> AsObject(object? value) =>
        value as Dictionary<string, object?> ?? throw new OnePasswordException("1Password returned data in an unexpected format.");
}
