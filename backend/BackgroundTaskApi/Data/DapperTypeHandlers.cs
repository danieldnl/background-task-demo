using System.Data;
using Dapper;

namespace BackgroundTaskApi.Data;

/// <summary>
/// Type handlers do Dapper para tipos que o SQLite não mapeia nativamente.
///
/// SQLite não possui tipos DATE, UUID ou BOOLEAN nativos — tudo é TEXT, INTEGER ou REAL.
/// Esses handlers garantem a conversão correta em ambas as direções:
///   Objeto .NET → parâmetro SQL (SetValue)
///   Resultado SQL → objeto .NET (Parse)
///
/// Registre-os uma única vez na inicialização da aplicação via
/// DapperTypeHandlers.Register().
/// </summary>
public static class DapperTypeHandlers
{
    public static void Register()
    {
        SqlMapper.AddTypeHandler(new GuidTypeHandler());
        SqlMapper.AddTypeHandler(new DateTimeTypeHandler());
        SqlMapper.AddTypeHandler(new NullableDateTimeTypeHandler());
    }
}

/// <summary>
/// Guid ↔ TEXT (SQLite não possui tipo UUID nativo).
/// Armazena no formato "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx".
/// </summary>
public class GuidTypeHandler : SqlMapper.TypeHandler<Guid>
{
    public override void SetValue(IDbDataParameter parameter, Guid value)
        => parameter.Value = value.ToString();

    public override Guid Parse(object value)
        => Guid.Parse(value.ToString()!);
}

/// <summary>
/// DateTime ↔ TEXT ISO 8601 com designador 'Z' (UTC round-trip).
/// </summary>
public class DateTimeTypeHandler : SqlMapper.TypeHandler<DateTime>
{
    public override void SetValue(IDbDataParameter parameter, DateTime value)
        => parameter.Value = value.ToString("o"); // Round-trip: "2025-01-15T10:30:00.0000000Z"

    public override DateTime Parse(object value)
        => DateTime.Parse(value.ToString()!, null, System.Globalization.DateTimeStyles.RoundtripKind);
}

/// <summary>
/// DateTime? ↔ TEXT ISO 8601 ou NULL (para CompletedAt, que é opcional).
/// </summary>
public class NullableDateTimeTypeHandler : SqlMapper.TypeHandler<DateTime?>
{
    public override void SetValue(IDbDataParameter parameter, DateTime? value)
        => parameter.Value = value.HasValue ? value.Value.ToString("o") : (object)DBNull.Value;

    public override DateTime? Parse(object value)
        => value is null or DBNull
            ? null
            : DateTime.Parse(value.ToString()!, null, System.Globalization.DateTimeStyles.RoundtripKind);
}
