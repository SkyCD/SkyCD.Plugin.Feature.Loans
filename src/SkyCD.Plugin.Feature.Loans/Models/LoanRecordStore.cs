using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Plugin.Feature.Loans.Models;

internal sealed class LoanRecordStore<T>(IPluginCollection collection) where T : class
{
    private static readonly JsonSerializerOptions Options = new() { IgnoreReadOnlyProperties = true };

    internal T? Get(string id) => collection.Get(id) is { } record ? Read(record) : null;

    internal IReadOnlyList<T> GetAll(Func<PluginDocumentRecord, bool>? matches = null) =>
        (matches is null ? collection.GetAll() : collection.GetAll().Where(matches)).Select(Read).ToArray();

    internal void Save(string id, T record) =>
        collection.Upsert(id, ReadFields(JsonSerializer.SerializeToElement(record, Options)));

    private static T Read(PluginDocumentRecord record)
    {
        var fields = new Dictionary<string, object?>(record.Fields, StringComparer.Ordinal)
        {
            ["Id"] = record.Id
        };
        return JsonSerializer.SerializeToElement(fields).Deserialize<T>(Options)!;
    }

    private static Dictionary<string, object?> ReadFields(JsonElement record) =>
        record.EnumerateObject().ToDictionary(field => field.Name, field => ReadValue(field.Value), StringComparer.Ordinal);

    private static object? ReadValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => ReadFields(value),
        JsonValueKind.Array => value.EnumerateArray().Select(ReadValue).ToArray(),
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.TryGetInt64(out var number) ? number : value.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };
}
