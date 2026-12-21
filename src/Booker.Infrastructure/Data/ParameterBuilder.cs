using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlClient.Server;

namespace Booker.Infrastructure.Data;

/// <summary>
/// Builds explicitly typed stored procedure parameters. AddWithValue is never used (spec §7).
/// Keep a reference to read output and return values after execution.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Method names deliberately mirror SQL Server type names (INT, DECIMAL, CHAR).")]
public sealed class ParameterBuilder
{
    private const string ReturnValueName = "@__return";
    private readonly List<SqlParameter> _parameters = [];

    internal IReadOnlyList<SqlParameter> Parameters => _parameters;

    public ParameterBuilder Int(string name, int? value) => Add(name, SqlDbType.Int, value);

    public ParameterBuilder BigInt(string name, long? value) => Add(name, SqlDbType.BigInt, value);

    public ParameterBuilder SmallInt(string name, short? value) => Add(name, SqlDbType.SmallInt, value);

    public ParameterBuilder TinyInt(string name, byte? value) => Add(name, SqlDbType.TinyInt, value);

    public ParameterBuilder Bit(string name, bool? value) => Add(name, SqlDbType.Bit, value);

    public ParameterBuilder UniqueIdentifier(string name, Guid? value) => Add(name, SqlDbType.UniqueIdentifier, value);

    public ParameterBuilder DateTime2(string name, DateTime? value, byte scale = 0)
    {
        if (value is { Kind: DateTimeKind.Local })
        {
            throw new ArgumentException("Booker stores UTC instants only. Convert before passing.", nameof(value));
        }

        return Add(name, SqlDbType.DateTime2, value, scale: scale);
    }

    public ParameterBuilder Date(string name, DateOnly? value) =>
        Add(name, SqlDbType.Date, value?.ToDateTime(TimeOnly.MinValue));

    public ParameterBuilder Time(string name, TimeOnly? value) =>
        Add(name, SqlDbType.Time, value?.ToTimeSpan(), scale: 0);

    public ParameterBuilder DateTimeOffset(string name, DateTimeOffset? value, byte scale = 0) =>
        Add(name, SqlDbType.DateTimeOffset, value?.ToUniversalTime(), scale: scale);

    public ParameterBuilder Decimal(string name, decimal? value, byte precision = 19, byte scale = 4) =>
        Add(name, SqlDbType.Decimal, value, precision: precision, scale: scale);

    /// <param name="size">Declared length, or -1 for NVARCHAR(MAX).</param>
    public ParameterBuilder NVarChar(string name, string? value, int size) => AddString(name, SqlDbType.NVarChar, value, size);

    /// <param name="size">Declared length, or -1 for VARCHAR(MAX).</param>
    public ParameterBuilder VarChar(string name, string? value, int size) => AddString(name, SqlDbType.VarChar, value, size);

    public ParameterBuilder Char(string name, string? value, int size) => AddString(name, SqlDbType.Char, value, size);

    public ParameterBuilder Binary(string name, byte[]? value, int size) => Add(name, SqlDbType.Binary, value, size: size);

    public ParameterBuilder VarBinary(string name, byte[]? value, int size) => Add(name, SqlDbType.VarBinary, value, size: size);

    /// <summary>Table-valued parameter. <paramref name="typeName"/> must be a dbo.KB_TT_ type.</summary>
    public ParameterBuilder Structured(string name, string typeName, IReadOnlyCollection<SqlDataRecord> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (!typeName.StartsWith("dbo.KB_TT_", StringComparison.Ordinal))
        {
            throw new ArgumentException("Table types must be dbo.KB_TT_ types.", nameof(typeName));
        }

        _parameters.Add(new SqlParameter(Validate(name), SqlDbType.Structured)
        {
            TypeName = typeName,
            // SqlClient requires null (not an empty enumerable) for an empty TVP.
            Value = rows.Count == 0 ? null : rows,
        });
        return this;
    }

    /// <summary>Convenience for dbo.KB_TT_IdList.</summary>
    public ParameterBuilder IdList(string name, IEnumerable<long> ids)
    {
        var metadata = new SqlMetaData("Id", SqlDbType.BigInt);
        var rows = ids.Distinct().Select(id =>
        {
            var record = new SqlDataRecord(metadata);
            record.SetInt64(0, id);
            return record;
        }).ToList();
        return Structured(name, "dbo.KB_TT_IdList", rows);
    }

    /// <summary>dbo.KB_TT_Text: distinct text values.</summary>
    public ParameterBuilder Texts(string name, IEnumerable<string> values)
    {
        var metadata = new SqlMetaData("Value", SqlDbType.NVarChar, 100);
        var rows = values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Select(v =>
        {
            var record = new SqlDataRecord(metadata);
            record.SetString(0, v);
            return record;
        }).ToList();
        return Structured(name, "dbo.KB_TT_Text", rows);
    }

    /// <summary>dbo.KB_TT_CultureText: (Culture, TextKey, TextValue) rows.</summary>
    public ParameterBuilder CultureTexts(string name, IEnumerable<(string Culture, string TextKey, string TextValue)> rows)
    {
        SqlMetaData[] metadata =
        [
            new("Culture", SqlDbType.VarChar, 10),
            new("TextKey", SqlDbType.VarChar, 200),
            new("TextValue", SqlDbType.NVarChar, 400),
        ];
        var records = rows.Select(row =>
        {
            var record = new SqlDataRecord(metadata);
            record.SetString(0, row.Culture);
            record.SetString(1, row.TextKey);
            record.SetString(2, row.TextValue);
            return record;
        }).ToList();
        return Structured(name, "dbo.KB_TT_CultureText", records);
    }

    /// <summary>dbo.KB_TT_FieldOption: one row per option and culture.</summary>
    public ParameterBuilder FieldOptions(string name, IEnumerable<(string OptionKey, short SortOrder, string Culture, string Label)> rows)
    {
        SqlMetaData[] metadata =
        [
            new("OptionKey", SqlDbType.VarChar, 50),
            new("SortOrder", SqlDbType.SmallInt),
            new("Culture", SqlDbType.VarChar, 10),
            new("Label", SqlDbType.NVarChar, 200),
        ];
        var records = rows.Select(row =>
        {
            var record = new SqlDataRecord(metadata);
            record.SetString(0, row.OptionKey);
            record.SetInt16(1, row.SortOrder);
            record.SetString(2, row.Culture);
            record.SetString(3, row.Label);
            return record;
        }).ToList();
        return Structured(name, "dbo.KB_TT_FieldOption", records);
    }

    /// <summary>dbo.KB_TT_WeeklyInterval: (DayOfWeek ISO 1-7, StartLocal, EndLocal, Kind) rows.</summary>
    public ParameterBuilder WeeklyIntervals(string name, IEnumerable<Domain.Management.WeeklyInterval> intervals)
    {
        SqlMetaData[] metadata =
        [
            new("DayOfWeek", SqlDbType.TinyInt),
            new("StartLocal", SqlDbType.Time, 0, 0),
            new("EndLocal", SqlDbType.Time, 0, 0),
            new("Kind", SqlDbType.VarChar, 10),
        ];
        var records = intervals.Select(interval =>
        {
            var record = new SqlDataRecord(metadata);
            record.SetByte(0, checked((byte)interval.DayOfWeek));
            record.SetTimeSpan(1, interval.Start.ToTimeSpan());
            record.SetTimeSpan(2, interval.End.ToTimeSpan());
            record.SetString(3, interval.Kind.ToString());
            return record;
        }).ToList();
        return Structured(name, "dbo.KB_TT_WeeklyInterval", records);
    }

    /// <summary>dbo.KB_TT_ServiceRequirement rows, numbered in order from 1.</summary>
    public ParameterBuilder ServiceRequirements(string name, IEnumerable<Application.Management.ServiceRequirement> requirements)
    {
        SqlMetaData[] metadata =
        [
            new("Ordinal", SqlDbType.TinyInt),
            new("Kind", SqlDbType.VarChar, 10),
            new("ResourceTypeId", SqlDbType.Int),
            new("Quantity", SqlDbType.TinyInt),
            new("OffsetMinutes", SqlDbType.SmallInt),
            new("DurationMinutes", SqlDbType.SmallInt),
        ];
        var records = requirements.Select((requirement, index) =>
        {
            var record = new SqlDataRecord(metadata);
            record.SetByte(0, checked((byte)(index + 1)));
            record.SetString(1, requirement.Kind.ToString());
            SetNullable(record, 2, requirement.ResourceTypeId, (r, i, v) => r.SetInt32(i, v));
            record.SetByte(3, checked((byte)requirement.Quantity));
            record.SetInt16(4, checked((short)requirement.OffsetMinutes));
            SetNullable(record, 5, requirement.DurationMinutes, (r, i, v) => r.SetInt16(i, checked((short)v)));
            return record;
        }).ToList();
        return Structured(name, "dbo.KB_TT_ServiceRequirement", records);
    }

    /// <summary>dbo.KB_TT_IdAmount: ids with an optional amount.</summary>
    public ParameterBuilder IdAmounts(string name, IEnumerable<(long Id, decimal? Amount)> rows)
    {
        SqlMetaData[] metadata = [new("Id", SqlDbType.BigInt), new("Amount", SqlDbType.Decimal, 19, 4)];
        var records = rows.Select(row =>
        {
            var record = new SqlDataRecord(metadata);
            record.SetInt64(0, row.Id);
            SetNullable(record, 1, row.Amount, (r, i, v) => r.SetDecimal(i, v));
            return record;
        }).ToList();
        return Structured(name, "dbo.KB_TT_IdAmount", records);
    }

    /// <summary>dbo.KB_TT_AppointmentService rows.</summary>
    public ParameterBuilder AppointmentServices(string name, IEnumerable<Application.Booking.PlannedService> services)
    {
        SqlMetaData[] metadata =
        [
            new("SequenceNo", SqlDbType.TinyInt),
            new("ServiceId", SqlDbType.Int),
            new("StartOffsetMinutes", SqlDbType.SmallInt),
            new("DurationMinutes", SqlDbType.SmallInt),
            new("PreparationMinutes", SqlDbType.SmallInt),
            new("CleanupMinutes", SqlDbType.SmallInt),
            new("PricingMode", SqlDbType.VarChar, 10),
            new("PriceAmount", SqlDbType.Decimal, 19, 4),
        ];
        var records = services.Select(s =>
        {
            var record = new SqlDataRecord(metadata);
            record.SetByte(0, checked((byte)s.SequenceNo));
            record.SetInt32(1, s.ServiceId);
            record.SetInt16(2, checked((short)s.StartOffsetMinutes));
            record.SetInt16(3, checked((short)s.DurationMinutes));
            record.SetInt16(4, checked((short)s.PreparationMinutes));
            record.SetInt16(5, checked((short)s.CleanupMinutes));
            record.SetString(6, s.PricingMode.ToString());
            SetNullable(record, 7, s.PriceAmount, (r, i, v) => r.SetDecimal(i, v));
            return record;
        }).ToList();
        return Structured(name, "dbo.KB_TT_AppointmentService", records);
    }

    /// <summary>dbo.KB_TT_Allocation rows (staff or resources).</summary>
    public ParameterBuilder Allocations(string name, IEnumerable<Application.Booking.PlannedAllocation> allocations)
    {
        SqlMetaData[] metadata =
        [
            new("RowNo", SqlDbType.SmallInt),
            new("OwnerId", SqlDbType.Int),
            new("SequenceNo", SqlDbType.TinyInt),
            new("Quantity", SqlDbType.SmallInt),
            new("StartUtc", SqlDbType.DateTime2, 0, 0),
            new("EndUtc", SqlDbType.DateTime2, 0, 0),
            new("BlockStartUtc", SqlDbType.DateTime2, 0, 0),
            new("BlockEndUtc", SqlDbType.DateTime2, 0, 0),
        ];
        var records = allocations.Select((a, index) =>
        {
            var record = new SqlDataRecord(metadata);
            record.SetInt16(0, checked((short)(index + 1)));
            record.SetInt32(1, a.OwnerId);
            record.SetByte(2, checked((byte)a.SequenceNo));
            record.SetInt16(3, checked((short)a.Quantity));
            record.SetDateTime(4, a.Span.Start);
            record.SetDateTime(5, a.Span.End);
            record.SetDateTime(6, a.Block.Start);
            record.SetDateTime(7, a.Block.End);
            return record;
        }).ToList();
        return Structured(name, "dbo.KB_TT_Allocation", records);
    }

    /// <summary>dbo.KB_TT_Attendee rows; the first is the primary attendee.</summary>
    public ParameterBuilder Attendees(string name, IEnumerable<Application.Booking.BookingAttendee> attendees)
    {
        SqlMetaData[] metadata =
        [
            new("RowNo", SqlDbType.SmallInt),
            new("CustomerId", SqlDbType.BigInt),
            new("ServiceRecipientId", SqlDbType.BigInt),
            new("IsPrimary", SqlDbType.Bit),
            new("Places", SqlDbType.SmallInt),
        ];
        var records = attendees.Select((a, index) =>
        {
            var record = new SqlDataRecord(metadata);
            record.SetInt16(0, checked((short)(index + 1)));
            record.SetInt64(1, a.CustomerId);
            SetNullable(record, 2, a.ServiceRecipientId, (r, i, v) => r.SetInt64(i, v));
            record.SetBoolean(3, index == 0);
            record.SetInt16(4, checked((short)a.Places));
            return record;
        }).ToList();
        return Structured(name, "dbo.KB_TT_Attendee", records);
    }

    private static void SetNullable<T>(SqlDataRecord record, int ordinal, T? value, Action<SqlDataRecord, int, T> set)
        where T : struct
    {
        if (value is { } v)
        {
            set(record, ordinal, v);
        }
        else
        {
            record.SetDBNull(ordinal);
        }
    }

    public ParameterBuilder OutputInt(string name) => AddOutput(name, SqlDbType.Int);

    public ParameterBuilder OutputBigInt(string name) => AddOutput(name, SqlDbType.BigInt);

    public ParameterBuilder OutputUniqueIdentifier(string name) => AddOutput(name, SqlDbType.UniqueIdentifier);

    public ParameterBuilder OutputNVarChar(string name, int size) => AddOutput(name, SqlDbType.NVarChar, size);

    public ParameterBuilder ReturnValue()
    {
        _parameters.Add(new SqlParameter(ReturnValueName, SqlDbType.Int) { Direction = ParameterDirection.ReturnValue });
        return this;
    }

    /// <summary>Reads an output parameter after execution. Returns default for NULL.</summary>
    public T? GetOutput<T>(string name)
    {
        var parameter = _parameters.SingleOrDefault(p => p.ParameterName == name && p.Direction is ParameterDirection.Output or ParameterDirection.InputOutput)
                        ?? throw new InvalidOperationException($"No output parameter named {name}.");
        return parameter.Value is null or DBNull ? default : (T)parameter.Value;
    }

    public int GetReturnValue()
    {
        var parameter = _parameters.SingleOrDefault(p => p.Direction == ParameterDirection.ReturnValue)
                        ?? throw new InvalidOperationException("No return value parameter was added.");
        return parameter.Value is int value ? value : 0;
    }

    private ParameterBuilder AddString(string name, SqlDbType type, string? value, int size)
    {
        if (size != -1 && value is not null && value.Length > size)
        {
            throw new ArgumentException($"Value for {name} exceeds its declared length of {size}.", nameof(value));
        }

        return Add(name, type, value, size: size);
    }

    private ParameterBuilder Add(string name, SqlDbType type, object? value, int? size = null, byte? precision = null, byte? scale = null)
    {
        var parameter = new SqlParameter(Validate(name), type) { Value = value ?? DBNull.Value };
        if (size is not null)
        {
            parameter.Size = size.Value;
        }

        if (precision is not null)
        {
            parameter.Precision = precision.Value;
        }

        if (scale is not null)
        {
            parameter.Scale = scale.Value;
        }

        _parameters.Add(parameter);
        return this;
    }

    private ParameterBuilder AddOutput(string name, SqlDbType type, int? size = null)
    {
        var parameter = new SqlParameter(Validate(name), type) { Direction = ParameterDirection.Output };
        if (size is not null)
        {
            parameter.Size = size.Value;
        }

        _parameters.Add(parameter);
        return this;
    }

    private string Validate(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name[0] != '@')
        {
            throw new ArgumentException("Parameter names must start with '@'.", nameof(name));
        }

        if (_parameters.Any(p => p.ParameterName == name))
        {
            throw new ArgumentException($"Parameter {name} was added twice.", nameof(name));
        }

        return name;
    }
}
