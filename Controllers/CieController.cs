using System.Security.Claims;
using Back_end_RepostesSAE.Models;
using Back_end_RepostesSAE.Models.Dto;
using Back_end_RepostesSAE.Repositories;
using Back_end_RepostesSAE.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Back_end_RepostesSAE.Controllers;

[ApiController]
[Route("api/clinical/cie")]
[Produces("application/json")]
[Authorize(Roles = "ESPECIALISTA")]
public sealed class CieController(
    ICieRepository cieRepository,
    IScopeRepository scopeRepository,
    IConfiguration configuration) : ControllerBase
{
    // Igual que en los demás controladores clínicos: cualquier tipo de especialista aplica
    // CIE a sus alumnos, no solo Psicología.
    private int[] PsicologiaAreaIds =>
        configuration.GetSection("TodasLasAreaIds").Get<int[]>() ?? [1, 2, 3, 4];

    [HttpGet("catalogos/dimensiones")]
    public async Task<IActionResult> GetDimensiones()
    {
        var items = await cieRepository.GetDimensionesCatalogo();
        return Ok(ApiResponse<IReadOnlyList<CieDimensionDto>>.Ok(items));
    }

    [HttpGet("evaluaciones")]
    public async Task<IActionResult> GetEvaluaciones(
        [FromQuery] Guid? studentId = null,
        [FromQuery] int? schoolYearId = null,
        [FromQuery] int? dimensionId = null)
    {
        var userId = GetCurrentUserId();
        if (userId == null) return Unauthorized();

        var schoolIds = await scopeRepository.GetAllowedSchoolIds(userId.Value);
        var items = await cieRepository.GetEvaluaciones(
            schoolIds, PsicologiaAreaIds, studentId, schoolYearId, dimensionId);

        return Ok(ApiResponse<IEnumerable<CieEvaluacionListItemDto>>.Ok(items));
    }

    [HttpPost("evaluaciones")]
    public async Task<IActionResult> CreateEvaluacion([FromBody] CreateCieEvaluacionRequest request)
    {
        if (request.ClientRequestId == Guid.Empty)
            return BadRequest("El identificador de solicitud no puede estar vacío.");
        if (request.AlumnoId == Guid.Empty || request.CicloId <= 0 || request.DimensionId <= 0)
            return BadRequest("Alumno, ciclo escolar y dimensión son obligatorios.");

        var userId = GetCurrentUserId();
        if (userId == null) return Unauthorized();

        if (!await IsStudentInScope(userId.Value, request.AlumnoId))
            return Forbid();

        if (!await cieRepository.IsStudentRegisteredForYear(request.AlumnoId, request.CicloId))
            return BadRequest("El alumno no está inscrito en el ciclo escolar seleccionado.");

        if (request.Respuestas != null)
        {
            var errorRespuestas = await ValidarRespuestas(request.DimensionId, request.Respuestas);
            if (errorRespuestas != null) return BadRequest(errorRespuestas);
        }
        var dimension = await cieRepository.GetIndicadoresDimension(request.DimensionId);
        if (dimension.Count == 0) return BadRequest("Seleccione una dimensión con indicadores disponibles.");

        var momento = CieMomento.Normalizar(request.Momento);
        if (momento == null)
            return BadRequest("Momento inválido. Usa INICIAL, SEGUIMIENTO o FINAL.");

        var (baseId, error) = await ResolverEvaluacionBase(
            request.AlumnoId, request.DimensionId, momento, request.EvaluacionBaseId, evaluacion: null);
        if (error != null) return BadRequest(error);

        request.Momento = momento;
        request.EvaluacionBaseId = baseId;

        try
        {
            var id = await cieRepository.CreateEvaluacion(userId.Value, request);
            return StatusCode(201, ApiResponse<int>.Created(id));
        }
        catch (InvalidOperationException ex) { return Conflict(ex.Message); }
    }

    [HttpPost("evaluaciones/{id:int}/respuestas")]
    public async Task<IActionResult> UpsertRespuestas(int id, [FromBody] UpsertCieRespuestasRequest request)
    {
        var userId = GetCurrentUserId();
        if (userId == null) return Unauthorized();

        var alumnoId = await cieRepository.GetEvaluacionAlumnoId(id);
        if (alumnoId == null) return NotFound("Evaluación CIE no encontrada.");

        if (!await IsStudentInScope(userId.Value, alumnoId.Value))
            return Forbid();

        var info = (await cieRepository.GetEvaluacionInfo(id))!;
        var errorRespuestas = await ValidarRespuestas(info.DimensionId, request.Items);
        if (errorRespuestas != null) return BadRequest(errorRespuestas);
        await cieRepository.UpsertRespuestas(id, request.Items);
        return Ok(ApiResponse<object>.Ok(new { id }));
    }

    [HttpPost("evaluaciones/{id:int}/fonoarticulador")]
    public async Task<IActionResult> UpsertFonoarticulador(int id, [FromBody] UpsertCieFonoarticuladorRequest request)
    {
        var userId = GetCurrentUserId();
        if (userId == null) return Unauthorized();

        var alumnoId = await cieRepository.GetEvaluacionAlumnoId(id);
        if (alumnoId == null) return NotFound("Evaluación CIE no encontrada.");

        if (!await IsStudentInScope(userId.Value, alumnoId.Value))
            return Forbid();

        await cieRepository.UpsertFonoarticulador(id, request.Items);
        return Ok(ApiResponse<object>.Ok(new { id }));
    }

    /// <summary>
    /// Marca una evaluación existente como INICIAL, SEGUIMIENTO o FINAL y la liga a su base.
    /// Sirve para clasificar las evaluaciones que se crearon antes del antes/después.
    /// </summary>
    [HttpPut("evaluaciones/{id:int}/momento")]
    public async Task<IActionResult> UpdateMomento(int id, [FromBody] UpdateCieMomentoRequest request)
    {
        var userId = GetCurrentUserId();
        if (userId == null) return Unauthorized();

        var evaluacion = await cieRepository.GetEvaluacionInfo(id);
        if (evaluacion == null) return NotFound("Evaluación CIE no encontrada.");

        if (!await IsStudentInScope(userId.Value, evaluacion.AlumnoId))
            return Forbid();

        var momento = CieMomento.Normalizar(request.Momento);
        if (momento == null)
            return BadRequest("Momento inválido. Usa INICIAL, SEGUIMIENTO o FINAL.");

        var (baseId, error) = await ResolverEvaluacionBase(
            evaluacion.AlumnoId, evaluacion.DimensionId, momento, request.EvaluacionBaseId, evaluacion);
        if (error != null) return BadRequest(error);

        await cieRepository.UpdateMomento(id, momento, baseId);
        return Ok(ApiResponse<object>.Ok(new { id, momento, evaluacionBaseId = baseId }));
    }

    /// <summary>
    /// Compara dos evaluaciones CIE del mismo alumno y dimensión. Si no se manda antesId, se
    /// usa la evaluación base con la que está ligada la de "después".
    /// </summary>
    [HttpGet("evaluaciones/comparar")]
    public async Task<IActionResult> Comparar([FromQuery] int despuesId, [FromQuery] int? antesId = null)
    {
        var userId = GetCurrentUserId();
        if (userId == null) return Unauthorized();

        var despues = await cieRepository.GetEvaluacionInfo(despuesId);
        if (despues == null) return NotFound("Evaluación CIE no encontrada.");

        if (!await IsStudentInScope(userId.Value, despues.AlumnoId))
            return Forbid();

        var idAntes = antesId ?? despues.EvaluacionBaseId;
        if (idAntes == null)
            return BadRequest("La evaluación no está ligada a una evaluación base. Indica antesId.");
        if (idAntes == despuesId)
            return BadRequest("No se puede comparar una evaluación consigo misma.");

        var antes = await cieRepository.GetEvaluacionInfo(idAntes.Value);
        if (antes == null) return NotFound("Evaluación base no encontrada.");

        if (antes.AlumnoId != despues.AlumnoId || antes.DimensionId != despues.DimensionId)
            return BadRequest("Solo se pueden comparar evaluaciones del mismo alumno y la misma dimensión.");

        if (antes.CreatedAt >= despues.CreatedAt || antes.Fecha > despues.Fecha || antes.Momento == CieMomento.Final)
            return BadRequest("La evaluación base debe ser anterior y no puede ser FINAL.");
        var indicadores = await cieRepository.GetIndicadoresDimension(despues.DimensionId);
        var respuestas = await cieRepository.GetRespuestas(antes.Id, despues.Id);

        var comparacion = CieComparador.Comparar(antes, despues, indicadores, respuestas);
        return Ok(ApiResponse<CieComparacionDto>.Ok(comparacion));
    }

    /// <summary>
    /// Valida el ligado antes/después. INICIAL no lleva base; SEGUIMIENTO/FINAL se ligan a la
    /// base indicada o, si no se indica, a la INICIAL más reciente del alumno en esa dimensión.
    /// </summary>
    private async Task<(int? BaseId, string? Error)> ResolverEvaluacionBase(
        Guid alumnoId, int dimensionId, string momento, int? baseIdSolicitado, CieEvaluacionInfoDto? evaluacion)
    {
        if (momento == CieMomento.Inicial)
        {
            return baseIdSolicitado == null
                ? (null, null)
                : (null, "Una evaluación INICIAL no se liga a otra evaluación.");
        }

        if (baseIdSolicitado == null)
        {
            var ultimaInicial = await cieRepository.GetUltimaInicialId(alumnoId, dimensionId, evaluacion?.Id);
            if (ultimaInicial == null)
                return (null, "No hay una evaluación INICIAL de este alumno en esta dimensión. Registra primero la inicial.");
            baseIdSolicitado = ultimaInicial;
        }

        if (evaluacion != null && baseIdSolicitado == evaluacion.Id)
            return (null, "Una evaluación no puede ser su propia base.");

        var baseEval = await cieRepository.GetEvaluacionInfo(baseIdSolicitado.Value);
        if (baseEval == null)
            return (null, "La evaluación base no existe.");
        if (baseEval.AlumnoId != alumnoId || baseEval.DimensionId != dimensionId)
            return (null, "La evaluación base debe ser del mismo alumno y la misma dimensión.");
        if (baseEval.Momento == CieMomento.Final)
            return (null, "Una evaluación FINAL no puede usarse como base.");
        // La base siempre es anterior; así no se pueden formar ciclos entre evaluaciones.
        if (evaluacion != null && baseEval.CreatedAt >= evaluacion.CreatedAt)
            return (null, "La evaluación base debe ser anterior a esta evaluación.");

        return (baseEval.Id, null);
    }

    private async Task<string?> ValidarRespuestas(int dimensionId, IReadOnlyList<CieRespuestaUpsertItem> items)
    {
        var catalogo = await cieRepository.GetIndicadoresDimension(dimensionId);
        var ids = catalogo.SelectMany(i => i.Subindicadores).Select(s => s.Id).ToHashSet();
        if (items.Count == 0) return "Registre al menos una respuesta observada.";
        if (items.Select(i => i.SubindicadorId).Distinct().Count() != items.Count)
            return "Hay subindicadores repetidos.";
        if (items.Any(i => !ids.Contains(i.SubindicadorId)))
            return "Un subindicador no pertenece a la dimensión evaluada.";
        if (items.Any(i => i.NivelAyuda is < 0 or > 4))
            return "El nivel de ayuda debe estar entre 0 y 4.";
        if (items.Any(i => i.Observacion?.Length > 4000))
            return "La observación admite hasta 4000 caracteres.";
        if (!items.Any(i => i.Logrado.HasValue || i.NivelAyuda.HasValue))
            return "Registre al menos un resultado observado.";
        return null;
    }

    private async Task<bool> IsStudentInScope(Guid userId, Guid alumnoId)
    {
        var schoolIds = await scopeRepository.GetAllowedSchoolIds(userId);
        return await scopeRepository.IsStudentInScope(alumnoId, schoolIds, PsicologiaAreaIds);
    }

    private Guid? GetCurrentUserId()
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(claim, out var userId) ? userId : null;
    }
}
