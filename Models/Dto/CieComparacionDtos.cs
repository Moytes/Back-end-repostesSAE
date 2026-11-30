namespace Back_end_RepostesSAE.Models.Dto;

/// <summary>Momento de una evaluación CIE dentro del ciclo antes/después.</summary>
public static class CieMomento
{
    public const string Inicial = "INICIAL";
    public const string Seguimiento = "SEGUIMIENTO";
    public const string Final = "FINAL";

    public static readonly string[] Todos = [Inicial, Seguimiento, Final];

    /// <summary>Normaliza el valor recibido; null si no es un momento válido.</summary>
    public static string? Normalizar(string? momento)
    {
        var value = string.IsNullOrWhiteSpace(momento) ? Inicial : momento.Trim().ToUpperInvariant();
        return Todos.Contains(value) ? value : null;
    }
}

/// <summary>Resultado de comparar un subindicador entre las dos evaluaciones.</summary>
public static class CieCambio
{
    public const string Mejoro = "MEJORO";
    public const string Empeoro = "EMPEORO";
    public const string SinCambio = "SIN_CAMBIO";
    public const string SinDato = "SIN_DATO";
}

/// <summary>Datos mínimos de una evaluación CIE, usados también para validar el ligado.</summary>
public sealed class CieEvaluacionInfoDto
{
    public int Id { get; set; }
    public Guid AlumnoId { get; set; }
    public string AlumnoNombre { get; set; } = string.Empty;
    public int CicloId { get; set; }
    public int DimensionId { get; set; }
    public string? DimensionNombre { get; set; }
    public DateOnly Fecha { get; set; }
    public string Estado { get; set; } = "EN_PROCESO";
    public string Momento { get; set; } = CieMomento.Inicial;
    public int? EvaluacionBaseId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Respuesta de un subindicador en una evaluación (fila cruda para la comparación).</summary>
public sealed class CieRespuestaComparableDto
{
    public int EvaluacionId { get; set; }
    public int SubindicadorId { get; set; }
    public bool? Logrado { get; set; }
    public short? NivelAyuda { get; set; }
}

public sealed class CieComparacionDto
{
    public Guid AlumnoId { get; set; }
    public string AlumnoNombre { get; set; } = string.Empty;
    public int DimensionId { get; set; }
    public string? DimensionNombre { get; set; }
    public CieEvaluacionInfoDto Antes { get; set; } = null!;
    public CieEvaluacionInfoDto Despues { get; set; } = null!;
    public CieComparacionResumenDto Resumen { get; set; } = new();
    public List<CieComparacionIndicadorDto> Indicadores { get; set; } = [];
}

/// <summary>
/// Conteos descriptivos. Los campos de puntaje agregado se conservan como null
/// mientras no exista una metodología aprobada para calcularlos.
/// </summary>
public sealed class CieComparacionResumenDto
{
    public int TotalSubindicadores { get; set; }
    public int LogradosAntes { get; set; }
    public int LogradosDespues { get; set; }
    public decimal? PorcentajeAntes { get; set; }
    public decimal? PorcentajeDespues { get; set; }

    /// <summary>Diferencia en puntos porcentuales (después − antes).</summary>
    public decimal? DiferenciaPuntos { get; set; }

    /// <summary>Promedio del nivel de ayuda (0 = sin ayuda … 4 = máxima ayuda); null sin datos.</summary>
    public decimal? PromedioAyudaAntes { get; set; }
    public decimal? PromedioAyudaDespues { get; set; }

    public int Mejoraron { get; set; }
    public int Empeoraron { get; set; }
    public int SinCambio { get; set; }
    public int SinDato { get; set; }
}

public sealed class CieComparacionIndicadorDto
{
    public int IndicadorId { get; set; }
    public string? Codigo { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public int TotalSubindicadores { get; set; }
    public int LogradosAntes { get; set; }
    public int LogradosDespues { get; set; }
    public decimal? PorcentajeAntes { get; set; }
    public decimal? PorcentajeDespues { get; set; }
    public List<CieComparacionSubindicadorDto> Subindicadores { get; set; } = [];
}

public sealed class CieComparacionSubindicadorDto
{
    public int SubindicadorId { get; set; }
    public string? Codigo { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public bool? LogradoAntes { get; set; }
    public bool? LogradoDespues { get; set; }
    public short? NivelAyudaAntes { get; set; }
    public short? NivelAyudaDespues { get; set; }

    /// <summary>MEJORO, EMPEORO, SIN_CAMBIO o SIN_DATO.</summary>
    public string Cambio { get; set; } = CieCambio.SinDato;
}
