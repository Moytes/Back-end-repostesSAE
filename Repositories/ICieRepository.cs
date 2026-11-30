using Back_end_RepostesSAE.Models.Dto;

namespace Back_end_RepostesSAE.Repositories;

public interface ICieRepository
{
    Task<IReadOnlyList<CieDimensionDto>> GetDimensionesCatalogo();
    Task<IEnumerable<CieEvaluacionListItemDto>> GetEvaluaciones(
        int[] allowedSchoolIds, int[] attentionAreaIds, Guid? studentId, int? schoolYearId, int? dimensionId);
    Task<bool> IsStudentRegisteredForYear(Guid alumnoId, int cicloId);
    Task<int> CreateEvaluacion(Guid evaluadorId, CreateCieEvaluacionRequest request);
    Task<Guid?> GetEvaluacionAlumnoId(int evaluacionId);
    Task UpsertRespuestas(int evaluacionId, IReadOnlyList<CieRespuestaUpsertItem> items);
    Task UpsertFonoarticulador(int evaluacionId, IReadOnlyList<CieFonoarticuladorUpsertItem> items);

    // Antes/después
    Task<CieEvaluacionInfoDto?> GetEvaluacionInfo(int evaluacionId);
    Task<int?> GetUltimaInicialId(Guid alumnoId, int dimensionId, int? excluirId = null);
    Task UpdateMomento(int evaluacionId, string momento, int? evaluacionBaseId);
    Task<IReadOnlyList<CieIndicadorDto>> GetIndicadoresDimension(int dimensionId);
    Task<IReadOnlyList<CieRespuestaComparableDto>> GetRespuestas(params int[] evaluacionIds);
}
