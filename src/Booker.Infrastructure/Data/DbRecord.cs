using System.Data.Common;

namespace Booker.Infrastructure.Data;

/// <summary>
/// Typed, name-based access to the current row. Ordinals are resolved once per result set.
/// </summary>
public sealed class DbRecord
{
    private readonly DbDataReader _reader;
    private readonly Dictionary<string, int> _ordinals;

    internal DbRecord(DbDataReader reader)
    {
        _reader = reader;
        _ordinals = new Dictionary<string, int>(reader.FieldCount, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < reader.FieldCount; i++)
        {
            _ordinals[reader.GetName(i)] = i;
        }
    }

    public bool HasColumn(string name) => _ordinals.ContainsKey(name);

    public bool IsNull(string name) => _reader.IsDBNull(Ordinal(name));

    public int GetInt32(string name) => _reader.GetInt32(Ordinal(name));

    public int? GetNullableInt32(string name) => IsNull(name) ? null : GetInt32(name);

    public long GetInt64(string name) => _reader.GetInt64(Ordinal(name));

    public long? GetNullableInt64(string name) => IsNull(name) ? null : GetInt64(name);

    public short GetInt16(string name) => _reader.GetInt16(Ordinal(name));

    public byte GetByte(string name) => _reader.GetByte(Ordinal(name));

    public short? GetNullableInt16(string name) => IsNull(name) ? null : GetInt16(name);

    public decimal? GetNullableDecimal(string name) => IsNull(name) ? null : GetDecimal(name);

    public bool? GetNullableBoolean(string name) => IsNull(name) ? null : GetBoolean(name);

    /// <summary>Reads a TIME column.</summary>
    public TimeOnly GetTimeOnly(string name) => TimeOnly.FromTimeSpan(_reader.GetFieldValue<TimeSpan>(Ordinal(name)));

    /// <summary>Reads a non-null DATE column.</summary>
    public DateOnly GetDateOnly(string name) => DateOnly.FromDateTime(_reader.GetDateTime(Ordinal(name)));

    /// <summary>Reads a DATE column.</summary>
    public DateOnly? GetNullableDateOnly(string name) =>
        IsNull(name) ? null : DateOnly.FromDateTime(_reader.GetDateTime(Ordinal(name)));

    /// <summary>Reads a code column as an enum value. Codes are stored with the enum member's exact name.</summary>
    public TEnum GetEnum<TEnum>(string name) where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(GetString(name), ignoreCase: false, out var value) && Enum.IsDefined(value)
            ? value
            : throw new InvalidOperationException($"Column '{name}' holds an unknown {typeof(TEnum).Name} code.");

    public bool GetBoolean(string name) => _reader.GetBoolean(Ordinal(name));

    public Guid GetGuid(string name) => _reader.GetGuid(Ordinal(name));

    public decimal GetDecimal(string name) => _reader.GetDecimal(Ordinal(name));

    public string GetString(string name) => _reader.GetString(Ordinal(name));

    public string? GetNullableString(string name) => IsNull(name) ? null : GetString(name);

    /// <summary>Reads a DATETIME2 column as a UTC DateTime.</summary>
    public DateTime GetUtcDateTime(string name) => DateTime.SpecifyKind(_reader.GetDateTime(Ordinal(name)), DateTimeKind.Utc);

    public DateTime? GetNullableUtcDateTime(string name) => IsNull(name) ? null : GetUtcDateTime(name);

    public DateTimeOffset? GetNullableDateTimeOffset(string name) =>
        IsNull(name) ? null : _reader.GetFieldValue<DateTimeOffset>(Ordinal(name));

    /// <summary>Reads a BINARY/ROWVERSION column.</summary>
    public byte[] GetBytes(string name) => _reader.GetFieldValue<byte[]>(Ordinal(name));

    private int Ordinal(string name) =>
        _ordinals.TryGetValue(name, out var ordinal)
            ? ordinal
            : throw new InvalidOperationException($"Result set has no column named '{name}'.");
}
