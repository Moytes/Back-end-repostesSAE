using Back_end_RepostesSAE.Models.Dto;
using Back_end_RepostesSAE.Services;

namespace Back_end_RepostesSAE.Repositories;

public enum ResultadoEscritura
{
    Ok,
    NoEncontrada,
    /// <summary>La versión enviada no coincide: alguien más guardó cambios.</summary>
    Conflicto,
    /// <summary>El estado actual no permite la operación (p. ej. ya finalizada).</summary>
    EstadoInvalido
}

public interface IEvaluacionPedagogicaRepository
{
    Task<AlumnoContextoDto?> GetAlumnoContexto(Guid alumnoId);

    Task<IReadOnlyList<InstrumentoResumenDto>> GetInstrumentos(bool soloDisponibles);
    Task<InstrumentoDto?> GetInstrumento(int instrumentoId);

    // Administración de instrumentos (USEBEQ)
    Task<int> CrearInstrumento(CrearInstrumentoRequest req, Guid usuarioId, string rol);
    Task<bool> ActualizarEstadoInstrumento(int instrumentoId, string estado, string? nota, bool disponible, Guid usuarioId, string rol);
    Task<IReadOnlyList<InstrumentoHistorialDto>> GetHistorialInstrumento(int instrumentoId);

    Task<PaginaDto<EvaluacionPedListItemDto>> GetHistorial(Guid alumnoId, FiltroHistorial filtro, Guid usuarioId);
    Task<EvaluacionCabeceraDto?> GetCabecera(int evaluacionId);
    Task<EvaluacionDetalleDto?> GetDetalle(int evaluacionId, Guid usuarioId);
    Task<EvaluacionParaComparar?> GetParaComparar(int evaluacionId);

    /// <summary>Sigue la cadena de revisiones hasta la versión vigente de la evaluación.</summary>
    Task<EvaluacionCabeceraDto?> GetVigente(int evaluacionId);

    Task<int?> GetIdPorClientRequest(Guid usuarioId, Guid clientRequestId);

    /// <summary>Filtra los ids de asignaciones que realmente están asignadas al alumno.</summary>
    Task<int[]> FiltrarAsignacionesDelAlumno(Guid alumnoId, IReadOnlyCollection<int> asignacionIds);
    Task<IReadOnlyList<ActividadRelacionadaDto>> GetActividadesAlumno(Guid alumnoId);
    Task<List<ActividadRelacionadaDto>> GetActividadesRelacionadas(int[] evaluacionIds);

    Task<int> Crear(Guid alumnoId, int instrumentoId, string tipo, GuardarEvaluacionRequest req,
        Guid usuarioId, string rol, int? revisionDeId = null);
    Task<ResultadoEscritura> ActualizarBorrador(int evaluacionId, int version, GuardarEvaluacionRequest req,
        Guid usuarioId, string rol);
    Task<ResultadoEscritura> Finalizar(int evaluacionId, int version, bool esParcial, Guid usuarioId, string rol);
    Task<ResultadoEscritura> Anular(int evaluacionId, int version, string motivo, Guid usuarioId, string rol);

    Task<bool> TieneRevisionAbierta(int evaluacionId);

    Task<IReadOnlyList<EvaluacionPedListItemDto>> GetInicialesVigentes(Guid alumnoId, Guid usuarioId);
    /// <summary>Pares vigentes en orden de aplicación posterior descendente.</summary>
    Task<IReadOnlyList<ParComparableDto>> GetPares(Guid alumnoId);

    Task<IReadOnlyList<InterpretacionDto>> GetInterpretaciones(int evaluacionPosteriorId);
    Task<int> AgregarInterpretacion(int evaluacionPosteriorId, string texto, Guid usuarioId, string rol);

    Task<CumplimientoActividadesDto> GetCumplimiento(Guid alumnoId);
    Task<(int Finalizadas, int Borradores)> GetConteos(Guid alumnoId);
}
