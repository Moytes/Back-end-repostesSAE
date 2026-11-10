namespace Back_end_RepostesSAE.Models.Dto;

// Evaluaciones y avance por alumno (fase 3). Módulo pedagógico: no produce diagnósticos,
// probabilidades ni etiquetas clínicas.

public static class TipoEvaluacionPed
{
    public const string Inicial = "INICIAL";
    public const string Posterior = "POSTERIOR";
    public static readonly string[] Todos = [Inicial, Posterior];
}

public static class EstadoEvaluacionPed
{
    public const string Borrador = "BORRADOR";
    public const string Finalizada = "FINALIZADA";
    public const string Anulada = "ANULADA";
    public static readonly string[] Todos = [Borrador, Finalizada, Anulada];
}

public static class TipoEscala
{
    public const string Ordinal = "ORDINAL";
    public const string Dicotomica = "DICOTOMICA";
    public const string Nominal = "NOMINAL";
    public const string Intervalo = "INTERVALO";
}

public static class DireccionEscala
{
    public const string MayorEsMejor = "MAYOR_ES_MEJOR";
    public const string MenorEsMejor = "MENOR_ES_MEJOR";
    public const string SinDireccion = "SIN_DIRECCION";
}

/// <summary>Resultado de comparar un indicador entre la evaluación inicial y la posterior.</summary>
public static class CambioIndicador
{
    public const string Avance = "AVANCE";
    public const string SinCambio = "SIN_CAMBIO_OBSERVABLE";
    public const string Disminucion = "DISMINUCION";
    /// <summary>Hay valores en ambos momentos pero el instrumento no define qué sentido es mejora.</summary>
    public const string CambioSinDireccion = "CAMBIO_SIN_DIRECCION";
    public const string InformacionInsuficiente = "INFORMACION_INSUFICIENTE";
}

// ── Instrumento ──────────────────────────────────────────────────────────────

public sealed class InstrumentoResumenDto
{
    public int Id { get; set; }
    public string Clave { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public string EstadoValidacion { get; set; } = "PENDIENTE";
    public string? NotaValidacion { get; set; }
    public bool EsDemostracion { get; set; }
    public bool Disponible { get; set; }
    public DateTime? ValidadoEn { get; set; }

    /// <summary>Evaluaciones que usan esta versión (si hay, su estructura está congelada).</summary>
    public int EvaluacionesRegistradas { get; set; }
}

public sealed class InstrumentoDto
{
    public int Id { get; set; }
    public string Clave { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public string EstadoValidacion { get; set; } = "PENDIENTE";
    public string? NotaValidacion { get; set; }
    public bool EsDemostracion { get; set; }
    public bool Disponible { get; set; }
    public List<AreaInstrumentoDto> Areas { get; set; } = [];
    public List<EscalaDto> Escalas { get; set; } = [];
}

public sealed class AreaInstrumentoDto
{
    public int Id { get; set; }
    public string Clave { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }
    public List<IndicadorDto> Indicadores { get; set; } = [];
}

public sealed class IndicadorDto
{
    public int Id { get; set; }
    public int AreaId { get; set; }
    public int EscalaId { get; set; }
    public string Clave { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string? Ayuda { get; set; }
    public int Orden { get; set; }
}

public sealed class EscalaDto
{
    public int Id { get; set; }
    public string Clave { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Tipo { get; set; } = TipoEscala.Ordinal;
    public string Direccion { get; set; } = DireccionEscala.SinDireccion;
    public List<OpcionEscalaDto> Opciones { get; set; } = [];
}

public sealed class OpcionEscalaDto
{
    public int EscalaId { get; set; }
    public short Valor { get; set; }
    public string Etiqueta { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }
}

// ── Alumno ───────────────────────────────────────────────────────────────────

/// <summary>Contexto escolar mínimo para encabezados (sin CURP ni datos sensibles).</summary>
public sealed class AlumnoContextoDto
{
    public Guid Id { get; set; }
    public string NombreCompleto { get; set; } = string.Empty;
    public string? EscuelaNombre { get; set; }
    public string? Grupo { get; set; }
}

public sealed class PermisosAvanceDto
{
    public bool PuedeConsultar { get; set; }
    public bool PuedeRegistrar { get; set; }
    public bool PuedeAnularFinalizadas { get; set; }
}

public sealed class AlumnoAvanceContextoDto
{
    public AlumnoContextoDto Alumno { get; set; } = new();
    public PermisosAvanceDto Permisos { get; set; } = new();
}

// ── Evaluaciones ─────────────────────────────────────────────────────────────

public sealed class EvaluacionPedListItemDto
{
    public int Id { get; set; }
    public string Tipo { get; set; } = string.Empty;
    public string Estado { get; set; } = string.Empty;
    public DateOnly FechaAplicacion { get; set; }
    public TimeOnly? HoraAplicacion { get; set; }
    public int InstrumentoId { get; set; }
    public string InstrumentoNombre { get; set; } = string.Empty;
    public string InstrumentoVersion { get; set; } = string.Empty;
    public bool InstrumentoDemostracion { get; set; }
    public string[] Areas { get; set; } = [];
    public Guid ResponsableId { get; set; }
    public string? ResponsableNombre { get; set; }
    public string ResponsableRol { get; set; } = string.Empty;
    public bool EsParcial { get; set; }
    public int? EvaluacionInicialId { get; set; }
    public int? RevisionDeId { get; set; }
    public int? SustituidaPorId { get; set; }
    public bool EsPropia { get; set; }
}

public sealed class PaginaDto<T>
{
    public List<T> Items { get; set; } = [];
    public int Total { get; set; }
    public int Pagina { get; set; }
    public int TamanoPagina { get; set; }
}

public sealed class FiltroHistorial
{
    public DateOnly? Desde { get; set; }
    public DateOnly? Hasta { get; set; }
    public int? AreaId { get; set; }
    public string? Estado { get; set; }
    public int Pagina { get; set; } = 1;
    public int TamanoPagina { get; set; } = 20;
}

public sealed class RespuestaDto
{
    public int IndicadorId { get; set; }
    public short? Valor { get; set; }
    public bool NoEvaluado { get; set; }
    public string? Observacion { get; set; }
    public string? Evidencia { get; set; }
}

public sealed class ActividadRelacionadaDto
{
    public int AsignacionId { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public string? Estado { get; set; }
    public DateTime? FechaAsignacion { get; set; }
    public DateTime? FechaCompletado { get; set; }
}

public sealed class EvaluacionDetalleDto
{
    public int Id { get; set; }
    public Guid AlumnoId { get; set; }
    public int InstrumentoId { get; set; }
    public string Tipo { get; set; } = string.Empty;
    public string Estado { get; set; } = string.Empty;
    public DateOnly FechaAplicacion { get; set; }
    public TimeOnly? HoraAplicacion { get; set; }
    public int? EvaluacionInicialId { get; set; }
    public int? RevisionDeId { get; set; }
    public int? SustituidaPorId { get; set; }
    public Guid ResponsableId { get; set; }
    public string? ResponsableNombre { get; set; }
    public string ResponsableRol { get; set; } = string.Empty;
    public string? ContextoAplicacion { get; set; }
    public string? ApoyosUtilizados { get; set; }
    public string? Observaciones { get; set; }
    public bool EsParcial { get; set; }
    public string? JustificacionParcial { get; set; }
    public int Version { get; set; }
    public DateTime CreadoEn { get; set; }
    public DateTime? ActualizadoEn { get; set; }
    public DateTime? FinalizadoEn { get; set; }
    public DateTime? AnuladoEn { get; set; }
    public string? MotivoAnulacion { get; set; }
    public List<int> AreaIds { get; set; } = [];
    public List<RespuestaDto> Respuestas { get; set; } = [];
    public List<ActividadRelacionadaDto> Actividades { get; set; } = [];
    public bool EsPropia { get; set; }
}

/// <summary>Datos de una evaluación usados para validar reglas (sin respuestas).</summary>
public sealed class EvaluacionCabeceraDto
{
    public int Id { get; set; }
    public Guid AlumnoId { get; set; }
    public int InstrumentoId { get; set; }
    public string Tipo { get; set; } = string.Empty;
    public string Estado { get; set; } = string.Empty;
    public DateOnly FechaAplicacion { get; set; }
    public TimeOnly? HoraAplicacion { get; set; }
    public int? EvaluacionInicialId { get; set; }
    public int? RevisionDeId { get; set; }
    public int? SustituidaPorId { get; set; }
    public Guid ResponsableId { get; set; }
    public string ResponsableRol { get; set; } = string.Empty;
    public string? ContextoAplicacion { get; set; }
    public string? Observaciones { get; set; }
    public bool EsParcial { get; set; }
    public string? JustificacionParcial { get; set; }
    public int Version { get; set; }
    public DateTime CreadoEn { get; set; }
    public DateTime? FinalizadoEn { get; set; }
}

public sealed class GuardarEvaluacionRequest
{
    /// <summary>Identificador generado por el cliente para evitar altas duplicadas.</summary>
    public Guid? ClientRequestId { get; set; }

    /// <summary>Solo al crear.</summary>
    public Guid AlumnoId { get; set; }

    /// <summary>Solo al crear. En una posterior se toma el de la inicial.</summary>
    public int? InstrumentoId { get; set; }

    /// <summary>Solo al crear.</summary>
    public string? Tipo { get; set; }

    /// <summary>Obligatoria si Tipo = POSTERIOR.</summary>
    public int? EvaluacionInicialId { get; set; }

    public DateOnly? FechaAplicacion { get; set; }
    public TimeOnly? HoraAplicacion { get; set; }
    public List<int> AreaIds { get; set; } = [];
    public string? ContextoAplicacion { get; set; }
    public string? ApoyosUtilizados { get; set; }
    public string? Observaciones { get; set; }
    public string? JustificacionParcial { get; set; }
    public List<int> ActividadIds { get; set; } = [];
    public List<RespuestaDto> Respuestas { get; set; } = [];

    /// <summary>Solo al actualizar: versión que el cliente editó (control de concurrencia).</summary>
    public int? Version { get; set; }
}

public sealed class FinalizarEvaluacionRequest
{
    public int Version { get; set; }
}

public sealed class AnularEvaluacionRequest
{
    public int Version { get; set; }
    public string? Motivo { get; set; }
}

public sealed class InterpretacionRequest
{
    public string? Texto { get; set; }
}

public sealed class InterpretacionDto
{
    public int Id { get; set; }
    public string Texto { get; set; } = string.Empty;
    public Guid AutorId { get; set; }
    public string? AutorNombre { get; set; }
    public string AutorRol { get; set; } = string.Empty;
    public DateTime CreadoEn { get; set; }
}

// ── Comparación ──────────────────────────────────────────────────────────────

public sealed class ParComparableDto
{
    public int InicialId { get; set; }
    public DateOnly InicialFecha { get; set; }
    public int PosteriorId { get; set; }
    public DateOnly PosteriorFecha { get; set; }
    public int InstrumentoId { get; set; }
    public string InstrumentoNombre { get; set; } = string.Empty;
    public string InstrumentoVersion { get; set; } = string.Empty;
}

public sealed class ComparacionDto
{
    public AlumnoContextoDto Alumno { get; set; } = new();
    public InstrumentoResumenDto Instrumento { get; set; } = new();
    public EvaluacionComparadaDto Inicial { get; set; } = new();
    public EvaluacionComparadaDto Posterior { get; set; } = new();

    /// <summary>Si la inicial ligada fue corregida, aquí se indica qué revisión se usó.</summary>
    public string? NotaRevision { get; set; }

    public CoberturaDto Cobertura { get; set; } = new();
    public List<ComparacionAreaDto> Areas { get; set; } = [];
    public List<InterpretacionDto> Interpretaciones { get; set; } = [];
    public List<ActividadRelacionadaDto> ActividadesRelacionadas { get; set; } = [];

    public string AvisoCausalidad { get; set; } =
        "Los cambios observados entre ambas evaluaciones no demuestran por sí solos que una actividad " +
        "o intervención los haya causado. Interprételos junto con el contexto de aplicación y las observaciones.";

    public string? AvisoValidacion { get; set; }
}

public sealed class EvaluacionComparadaDto
{
    public int Id { get; set; }
    public DateOnly FechaAplicacion { get; set; }
    public TimeOnly? HoraAplicacion { get; set; }
    public string? ResponsableNombre { get; set; }
    public string ResponsableRol { get; set; } = string.Empty;
    public string? ContextoAplicacion { get; set; }
    public string? ApoyosUtilizados { get; set; }
    public string? Observaciones { get; set; }
    public bool EsParcial { get; set; }
    public string? JustificacionParcial { get; set; }
}

public sealed class CoberturaDto
{
    /// <summary>Indicadores del instrumento en las áreas que se compararon.</summary>
    public int IndicadoresTotales { get; set; }

    /// <summary>Indicadores con valor en ambos momentos (los únicos que se comparan).</summary>
    public int IndicadoresComparables { get; set; }

    public int Avance { get; set; }
    public int SinCambio { get; set; }
    public int Disminucion { get; set; }
    public int CambioSinDireccion { get; set; }
    public int InformacionInsuficiente { get; set; }
}

public sealed class ComparacionAreaDto
{
    public int AreaId { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public bool EvaluadaEnInicial { get; set; }
    public bool EvaluadaEnPosterior { get; set; }
    public CoberturaDto Cobertura { get; set; } = new();
    public List<ComparacionIndicadorDto> Indicadores { get; set; } = [];
}

public sealed class ComparacionIndicadorDto
{
    public int IndicadorId { get; set; }
    public string Clave { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string TipoEscala { get; set; } = string.Empty;
    public string Direccion { get; set; } = string.Empty;
    public ValorComparadoDto Inicial { get; set; } = new();
    public ValorComparadoDto Posterior { get; set; } = new();

    /// <summary>Ver <see cref="CambioIndicador"/>.</summary>
    public string Cambio { get; set; } = CambioIndicador.InformacionInsuficiente;

    /// <summary>Solo para escalas de intervalo; null en ordinales, dicotómicas y nominales.</summary>
    public decimal? Diferencia { get; set; }

    /// <summary>Por qué no se pudo comparar (si aplica).</summary>
    public string? Motivo { get; set; }
}

public sealed class ValorComparadoDto
{
    /// <summary>REGISTRADO, NO_EVALUADO o SIN_REGISTRO.</summary>
    public string Estado { get; set; } = "SIN_REGISTRO";
    public short? Valor { get; set; }
    public string? Etiqueta { get; set; }
    public int? Posicion { get; set; }
    public string? Observacion { get; set; }
    public string? Evidencia { get; set; }
}

// ── Resumen ──────────────────────────────────────────────────────────────────

public sealed class ResumenAvanceDto
{
    public AlumnoContextoDto Alumno { get; set; } = new();
    public PermisosAvanceDto Permisos { get; set; } = new();
    public int EvaluacionesFinalizadas { get; set; }
    public int Borradores { get; set; }

    /// <summary>Última comparación válida por instrumento (la más reciente primero).</summary>
    public List<ResumenInstrumentoDto> PorInstrumento { get; set; } = [];

    /// <summary>Bloque separado: cumplimiento de actividades, que NO es avance pedagógico.</summary>
    public CumplimientoActividadesDto CumplimientoActividades { get; set; } = new();

    public string NotaSeparacion { get; set; } =
        "El cumplimiento de actividades se muestra por separado: terminar actividades no significa " +
        "necesariamente que el aprendizaje haya mejorado.";
}

public sealed class ResumenInstrumentoDto
{
    public InstrumentoResumenDto Instrumento { get; set; } = new();
    public ParComparableDto? UltimaComparacion { get; set; }
    public CoberturaDto? Cobertura { get; set; }
    public List<EvolucionAreaDto> EvolucionPorArea { get; set; } = [];
    public List<IndicadorPendienteDto> IndicadoresPendientes { get; set; } = [];
}

public sealed class EvolucionAreaDto
{
    public int AreaId { get; set; }
    public string Nombre { get; set; } = string.Empty;
    /// <summary>Un punto por comparación válida, en orden cronológico.</summary>
    public List<PuntoEvolucionDto> Puntos { get; set; } = [];
}

public sealed class PuntoEvolucionDto
{
    public int InicialId { get; set; }
    public int PosteriorId { get; set; }
    public DateOnly PosteriorFecha { get; set; }
    public CoberturaDto Cobertura { get; set; } = new();
}

public sealed class IndicadorPendienteDto
{
    public int IndicadorId { get; set; }
    public string Clave { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string AreaNombre { get; set; } = string.Empty;
    public string Motivo { get; set; } = string.Empty;
}

public sealed class CumplimientoActividadesDto
{
    public int Asignadas { get; set; }
    public int Pendientes { get; set; }
    public int EnProgreso { get; set; }
    public int Completadas { get; set; }
    public int Evaluadas { get; set; }
}

/// <summary>Error de validación con mensajes por campo, compatible con ApiResponse.</summary>
public sealed class ApiErrorDto
{
    public int StatusCode { get; init; }
    public string Message { get; init; } = string.Empty;
    public string IntOpCode { get; init; } = "CL_400";
    public Dictionary<string, string> Errores { get; init; } = [];
}

// ── Administración de instrumentos ───────────────────────────────────────────

/// <summary>
/// Alta de una versión de instrumento. Siempre nace con validación PENDIENTE; el orden de
/// áreas, indicadores y opciones es el de las listas.
/// </summary>
public sealed class CrearInstrumentoRequest
{
    public string? Clave { get; set; }
    public string? Nombre { get; set; }
    public string? Version { get; set; }
    public string? Descripcion { get; set; }
    public bool EsDemostracion { get; set; }
    public List<CrearEscalaRequest> Escalas { get; set; } = [];
    public List<CrearAreaRequest> Areas { get; set; } = [];
}

public sealed class CrearEscalaRequest
{
    public string? Clave { get; set; }
    public string? Nombre { get; set; }
    public string? Tipo { get; set; }
    public string? Direccion { get; set; }
    public List<CrearOpcionRequest> Opciones { get; set; } = [];
}

public sealed class CrearOpcionRequest
{
    public short Valor { get; set; }
    public string? Etiqueta { get; set; }
    public string? Descripcion { get; set; }
}

public sealed class CrearAreaRequest
{
    public string? Clave { get; set; }
    public string? Nombre { get; set; }
    public string? Descripcion { get; set; }
    public List<CrearIndicadorRequest> Indicadores { get; set; } = [];
}

public sealed class CrearIndicadorRequest
{
    public string? Clave { get; set; }
    public string? Descripcion { get; set; }
    public string? Ayuda { get; set; }
    /// <summary>Clave de una escala del mismo instrumento.</summary>
    public string? Escala { get; set; }
}

public sealed class EstadoInstrumentoRequest
{
    /// <summary>PENDIENTE, VALIDADO o RETIRADO.</summary>
    public string? EstadoValidacion { get; set; }
    public string? NotaValidacion { get; set; }
    public bool Disponible { get; set; }
}

public sealed class InstrumentoHistorialDto
{
    public string Accion { get; set; } = string.Empty;
    public string? UsuarioNombre { get; set; }
    public string? UsuarioRol { get; set; }
    public DateTime Fecha { get; set; }
    public string? Detalle { get; set; }
}
