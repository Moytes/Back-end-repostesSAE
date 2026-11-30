using Back_end_RepostesSAE.Models;
using Back_end_RepostesSAE.Models.Dto;
using Back_end_RepostesSAE.Repositories;
using Back_end_RepostesSAE.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Back_end_RepostesSAE.Controllers;

/// <summary>
/// Evaluaciones y avance por alumno (fase 3). Herramienta de apoyo pedagógico: registra
/// evaluaciones inicial/posterior, las compara y muestra el avance separado del
/// cumplimiento de actividades. No genera diagnósticos ni usa IA.
///
/// Autorización: cualquier usuario autenticado entra al controlador, pero cada acción
/// exige un perfil configurado en "EvaluacionesPedagogicas:Perfiles" y que el alumno esté
/// en su alcance (ver <see cref="AccesoAvanceService"/>). Todo se valida en el servidor.
/// </summary>
[ApiController]
[Route("api/evaluaciones-pedagogicas")]
[Produces("application/json")]
[Authorize]
public sealed class EvaluacionesPedagogicasController(
    IEvaluacionPedagogicaRepository repo,
    IAccesoAvanceService acceso) : ControllerBase
{
    // ── Alumno ───────────────────────────────────────────────────────────────

    [HttpGet("alumnos/{alumnoId:guid}/contexto")]
    public async Task<IActionResult> GetContexto(Guid alumnoId)
    {
        var (permisos, fallo) = await Autorizar(alumnoId);
        if (fallo != null) return fallo;

        var alumno = await repo.GetAlumnoContexto(alumnoId);
        if (alumno == null) return Error(404, "Alumno no encontrado.");
        return Ok(ApiResponse<AlumnoAvanceContextoDto>.Ok(new() { Alumno = alumno, Permisos = permisos! }));
    }

    [HttpGet("alumnos/{alumnoId:guid}/evaluaciones")]
    public async Task<IActionResult> GetHistorial(Guid alumnoId, [FromQuery] FiltroHistorial filtro)
    {
        var (_, fallo) = await Autorizar(alumnoId);
        if (fallo != null) return fallo;

        if (filtro.Estado != null && !EstadoEvaluacionPed.Todos.Contains(filtro.Estado.Trim().ToUpperInvariant()))
            return Error(400, "Estado de filtro inválido.", new() { ["estado"] = "Use BORRADOR, FINALIZADA o ANULADA." });
        if (filtro.Desde is { } d && filtro.Hasta is { } h && d > h)
            return Error(400, "Rango de fechas inválido.", new() { ["hasta"] = "La fecha final debe ser igual o posterior a la inicial." });

        var pagina = await repo.GetHistorial(alumnoId, filtro, UsuarioId);
        return Ok(ApiResponse<PaginaDto<EvaluacionPedListItemDto>>.Ok(pagina));
    }

    [HttpGet("alumnos/{alumnoId:guid}/iniciales-vigentes")]
    public async Task<IActionResult> GetInicialesVigentes(Guid alumnoId)
    {
        var (_, fallo) = await Autorizar(alumnoId);
        if (fallo != null) return fallo;
        return Ok(ApiResponse<IReadOnlyList<EvaluacionPedListItemDto>>.Ok(await repo.GetInicialesVigentes(alumnoId, UsuarioId)));
    }

    [HttpGet("alumnos/{alumnoId:guid}/pares")]
    public async Task<IActionResult> GetPares(Guid alumnoId)
    {
        var (_, fallo) = await Autorizar(alumnoId);
        if (fallo != null) return fallo;
        return Ok(ApiResponse<IReadOnlyList<ParComparableDto>>.Ok(await repo.GetPares(alumnoId)));
    }

    [HttpGet("alumnos/{alumnoId:guid}/actividades")]
    public async Task<IActionResult> GetActividades(Guid alumnoId)
    {
        var (_, fallo) = await Autorizar(alumnoId);
        if (fallo != null) return fallo;
        return Ok(ApiResponse<IReadOnlyList<ActividadRelacionadaDto>>.Ok(await repo.GetActividadesAlumno(alumnoId)));
    }

    [HttpGet("alumnos/{alumnoId:guid}/resumen")]
    public async Task<IActionResult> GetResumen(Guid alumnoId)
    {
        var (permisos, fallo) = await Autorizar(alumnoId);
        if (fallo != null) return fallo;

        var alumno = await repo.GetAlumnoContexto(alumnoId);
        if (alumno == null) return Error(404, "Alumno no encontrado.");

        var resumen = await ResumenAvanceBuilder.Construir(repo, alumno);
        resumen.Permisos = permisos!;
        return Ok(ApiResponse<ResumenAvanceDto>.Ok(resumen));
    }

    // ── Instrumentos ─────────────────────────────────────────────────────────

    [HttpGet("instrumentos")]
    public async Task<IActionResult> GetInstrumentos([FromQuery] bool soloDisponibles = true)
    {
        if (!PuedeVerInstrumentos) return Error(403, "No tiene permiso para consultar evaluaciones.");
        return Ok(ApiResponse<IReadOnlyList<InstrumentoResumenDto>>.Ok(await repo.GetInstrumentos(soloDisponibles)));
    }

    [HttpGet("instrumentos/{id:int}")]
    public async Task<IActionResult> GetInstrumento(int id)
    {
        if (!PuedeVerInstrumentos) return Error(403, "No tiene permiso para consultar evaluaciones.");
        var instrumento = await repo.GetInstrumento(id);
        return instrumento == null
            ? Error(404, "Instrumento no encontrado.")
            : Ok(ApiResponse<InstrumentoDto>.Ok(instrumento));
    }

    /// <summary>
    /// Alta de una versión de instrumento (rol configurado en RolesGestionInstrumentos).
    /// Nace con validación PENDIENTE. Para cambiar un instrumento ya usado se publica una
    /// versión nueva; la anterior y sus evaluaciones no se alteran.
    /// </summary>
    [HttpPost("instrumentos")]
    public async Task<IActionResult> CrearInstrumento([FromBody] CrearInstrumentoRequest req)
    {
        if (acceso.UsuarioId(User) == null) return Unauthorized();
        if (!acceso.PuedeGestionarInstrumentos(User)) return Error(403, "No tiene permiso para administrar instrumentos.");

        var errores = InstrumentoReglas.Validar(req);
        if (errores.Count > 0) return Error(400, "Revise la estructura del instrumento.", errores);

        try
        {
            var id = await repo.CrearInstrumento(req, UsuarioId, Rol);
            return StatusCode(201, ApiResponse<object>.Created(new { id }));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Error(409, "Ya existe un instrumento con esa clave y versión. Use un número de versión nuevo.",
                new() { ["version"] = "Esta versión ya existe." });
        }
    }

    /// <summary>Registra la validación pedagógica (PENDIENTE/VALIDADO/RETIRADO) y la disponibilidad.</summary>
    [HttpPut("instrumentos/{id:int}/estado")]
    public async Task<IActionResult> CambiarEstadoInstrumento(int id, [FromBody] EstadoInstrumentoRequest req)
    {
        if (acceso.UsuarioId(User) == null) return Unauthorized();
        if (!acceso.PuedeGestionarInstrumentos(User)) return Error(403, "No tiene permiso para administrar instrumentos.");

        var estado = req.EstadoValidacion?.Trim().ToUpperInvariant();
        if (estado == null || !InstrumentoReglas.EstadosValidacion.Contains(estado))
            return Error(400, "Estado de validación inválido.", new() { ["estadoValidacion"] = "Use PENDIENTE, VALIDADO o RETIRADO." });
        if (estado == "VALIDADO" && string.IsNullOrWhiteSpace(req.NotaValidacion))
            return Error(400, "Falta la referencia de la validación.", new()
            {
                ["notaValidacion"] = "Indique el oficio, acta o referencia con que USEBEQ validó el instrumento."
            });
        if (req.NotaValidacion?.Length > EvaluacionPedagogicaReglas.MaxTexto)
            return Error(400, "Nota demasiado larga.", new() { ["notaValidacion"] = $"Máximo {EvaluacionPedagogicaReglas.MaxTexto} caracteres." });

        var instrumento = await repo.GetInstrumento(id);
        if (instrumento == null) return Error(404, "Instrumento no encontrado.");
        if (estado == "VALIDADO" && instrumento.EsDemostracion)
            return Error(400, "Un instrumento de demostración no puede marcarse como validado.");

        // Un instrumento retirado no se ofrece para nuevas evaluaciones.
        var disponible = estado != "RETIRADO" && req.Disponible;
        await repo.ActualizarEstadoInstrumento(id, estado, req.NotaValidacion, disponible, UsuarioId, Rol);
        return Ok(ApiResponse<object>.Ok(new { id, estadoValidacion = estado, disponible }));
    }

    [HttpGet("instrumentos/{id:int}/historial")]
    public async Task<IActionResult> GetHistorialInstrumento(int id)
    {
        if (!acceso.PuedeGestionarInstrumentos(User)) return Error(403, "No tiene permiso para administrar instrumentos.");
        return Ok(ApiResponse<IReadOnlyList<InstrumentoHistorialDto>>.Ok(await repo.GetHistorialInstrumento(id)));
    }

    // ── Evaluaciones ─────────────────────────────────────────────────────────

    [HttpGet("evaluaciones/{id:int}")]
    public async Task<IActionResult> GetDetalle(int id)
    {
        var cab = await repo.GetCabecera(id);
        if (cab == null) return Error(404, "Evaluación no encontrada.");
        var (_, fallo) = await Autorizar(cab.AlumnoId);
        if (fallo != null) return fallo;

        var detalle = await repo.GetDetalle(id, UsuarioId);
        return Ok(ApiResponse<EvaluacionDetalleDto>.Ok(detalle!));
    }

    [HttpPost("evaluaciones")]
    public async Task<IActionResult> Crear([FromBody] GuardarEvaluacionRequest req)
    {
        if (req.AlumnoId == Guid.Empty)
            return Error(400, "Datos incompletos.", new() { ["alumnoId"] = "Indique el alumno." });

        var (permisos, fallo) = await Autorizar(req.AlumnoId, requiereRegistro: true);
        if (fallo != null) return fallo;

        // Reenvío del mismo formulario: no se duplica.
        if (req.ClientRequestId is { } crid && await repo.GetIdPorClientRequest(UsuarioId, crid) is { } existente)
            return Ok(ApiResponse<object>.Ok(new { id = existente, version = (await repo.GetCabecera(existente))!.Version, duplicado = true }));

        var tipo = req.Tipo?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!TipoEvaluacionPed.Todos.Contains(tipo))
            return Error(400, "Tipo de evaluación inválido.", new() { ["tipo"] = "Seleccione inicial o posterior." });

        EvaluacionCabeceraDto? inicial = null;
        int instrumentoId;
        if (tipo == TipoEvaluacionPed.Posterior)
        {
            if (req.EvaluacionInicialId is { } iniId) inicial = await repo.GetCabecera(iniId);
            if (inicial == null)
                return Error(400, "Falta la evaluación inicial.", new()
                {
                    ["evaluacionInicialId"] = "La evaluación posterior requiere una evaluación inicial finalizada de referencia."
                });
            // El instrumento de la posterior es siempre el de su inicial: comparabilidad garantizada.
            instrumentoId = inicial.InstrumentoId;
            if (req.InstrumentoId is { } pedido && pedido != inicial.InstrumentoId)
                return Error(400, "Instrumento incompatible.", new()
                {
                    ["instrumentoId"] = "La evaluación posterior debe usar el mismo instrumento y versión que la inicial."
                });
        }
        else
        {
            instrumentoId = req.InstrumentoId ?? 0;
        }

        var instrumento = instrumentoId > 0 ? await repo.GetInstrumento(instrumentoId) : null;
        if (instrumento == null)
            return Error(400, "Instrumento inválido.", new() { ["instrumentoId"] = "Seleccione un instrumento." });

        var errores = EvaluacionPedagogicaReglas.ValidarBorrador(req, tipo, instrumento, inicial, req.AlumnoId, acceso.Hoy());
        await ValidarActividades(req, req.AlumnoId, errores);
        if (errores.Count > 0) return Error(400, "Revise los datos de la evaluación.", errores);

        var id = await repo.Crear(req.AlumnoId, instrumento.Id, tipo, req, UsuarioId, Rol);
        var version = (await repo.GetCabecera(id))!.Version;
        return StatusCode(201, ApiResponse<object>.Created(new { id, version }));
    }

    [HttpPut("evaluaciones/{id:int}")]
    public async Task<IActionResult> Actualizar(int id, [FromBody] GuardarEvaluacionRequest req)
    {
        var cab = await repo.GetCabecera(id);
        if (cab == null) return Error(404, "Evaluación no encontrada.");
        var (_, fallo) = await Autorizar(cab.AlumnoId, requiereRegistro: true);
        if (fallo != null) return fallo;

        if (cab.ResponsableId != UsuarioId)
            return Error(403, "Solo el responsable puede editar este borrador.");
        if (cab.Estado != EstadoEvaluacionPed.Borrador)
            return Error(409, "La evaluación ya no es un borrador. Para corregirla cree una revisión.");
        if (req.Version is not { } version)
            return Error(400, "Falta la versión del borrador.", new() { ["version"] = "Recargue la evaluación." });
        if (req.AlumnoId != Guid.Empty && req.AlumnoId != cab.AlumnoId)
            return Error(400, "No se puede cambiar el alumno de una evaluación.", new() { ["alumnoId"] = "El alumno no puede cambiarse." });
        if (req.InstrumentoId is { } instr && instr != cab.InstrumentoId)
            return Error(400, "No se puede cambiar el instrumento de una evaluación.", new() { ["instrumentoId"] = "Cree una nueva evaluación para usar otro instrumento." });

        // En una revisión la inicial de referencia no cambia; en un borrador normal sí puede.
        if (cab.RevisionDeId != null) req.EvaluacionInicialId = cab.EvaluacionInicialId;
        var inicial = cab.Tipo == TipoEvaluacionPed.Posterior && req.EvaluacionInicialId is { } iniId
            ? await repo.GetCabecera(iniId) : null;
        if (inicial != null && inicial.InstrumentoId != cab.InstrumentoId)
            return Error(400, "Instrumento incompatible.", new() { ["evaluacionInicialId"] = "La inicial usa otro instrumento o versión." });

        var instrumento = (await repo.GetInstrumento(cab.InstrumentoId))!;
        instrumento.Disponible = true; // Un borrador ya iniciado puede terminarse aunque el instrumento se haya retirado de nuevas altas.
        var errores = EvaluacionPedagogicaReglas.ValidarBorrador(req, cab.Tipo, instrumento, inicial, cab.AlumnoId, acceso.Hoy());
        await ValidarActividades(req, cab.AlumnoId, errores);
        if (errores.Count > 0) return Error(400, "Revise los datos de la evaluación.", errores);

        return await Responder(await repo.ActualizarBorrador(id, version, req, UsuarioId, Rol), id);
    }

    [HttpPost("evaluaciones/{id:int}/finalizar")]
    public async Task<IActionResult> Finalizar(int id, [FromBody] FinalizarEvaluacionRequest req)
    {
        var cab = await repo.GetCabecera(id);
        if (cab == null) return Error(404, "Evaluación no encontrada.");
        var (_, fallo) = await Autorizar(cab.AlumnoId, requiereRegistro: true);
        if (fallo != null) return fallo;

        if (cab.ResponsableId != UsuarioId)
            return Error(403, "Solo el responsable puede finalizar esta evaluación.");
        if (cab.Estado != EstadoEvaluacionPed.Borrador)
            return Error(409, "La evaluación ya no es un borrador.");
        if (cab.Version != req.Version)
            return Error(409, "La evaluación cambió desde que la abrió. Recárguela antes de finalizar.");

        if (cab.FechaAplicacion > acceso.Hoy())
            return Error(400, "Fecha inválida.", new() { ["fechaAplicacion"] = "La fecha de aplicación no puede ser futura." });

        var datos = (await repo.GetParaComparar(id))!;
        var instrumento = (await repo.GetInstrumento(cab.InstrumentoId))!;
        var (errores, esParcial) = EvaluacionPedagogicaReglas.ValidarFinalizacion(
            instrumento, datos.AreaIds, datos.Respuestas, cab.JustificacionParcial);
        if (errores.Count > 0) return Error(400, "La evaluación no puede finalizarse todavía.", errores);

        try
        {
            return await Responder(await repo.Finalizar(id, req.Version, esParcial, UsuarioId, Rol), id);
        }
        catch (ReglaEvaluacionException ex)
        {
            return Error(409, ex.Message, new() { [ex.Campo] = ex.Message });
        }
    }

    [HttpPost("evaluaciones/{id:int}/anular")]
    public async Task<IActionResult> Anular(int id, [FromBody] AnularEvaluacionRequest req)
    {
        var cab = await repo.GetCabecera(id);
        if (cab == null) return Error(404, "Evaluación no encontrada.");
        var (permisos, fallo) = await Autorizar(cab.AlumnoId, requiereRegistro: true);
        if (fallo != null) return fallo;

        var esResponsable = cab.ResponsableId == UsuarioId;
        if (cab.Estado == EstadoEvaluacionPed.Borrador && !esResponsable)
            return Error(403, "Solo el responsable puede descartar su borrador.");
        if (cab.Estado == EstadoEvaluacionPed.Finalizada && !esResponsable && !permisos!.PuedeAnularFinalizadas)
            return Error(403, "No tiene permiso para anular evaluaciones finalizadas de otros responsables.");
        if (cab.Estado == EstadoEvaluacionPed.Anulada)
            return Error(409, "La evaluación ya está anulada.");

        if (EvaluacionPedagogicaReglas.ValidarMotivoAnulacion(req.Motivo) is { } errorMotivo)
            return Error(400, errorMotivo, new() { ["motivo"] = errorMotivo });

        return await Responder(await repo.Anular(id, req.Version, req.Motivo!, UsuarioId, Rol), id);
    }

    /// <summary>
    /// Corrige una evaluación finalizada sin perder la original: crea un borrador copia que,
    /// al finalizarse, sustituye a la original (que se conserva intacta).
    /// </summary>
    [HttpPost("evaluaciones/{id:int}/revision")]
    public async Task<IActionResult> CrearRevision(int id)
    {
        var cab = await repo.GetCabecera(id);
        if (cab == null) return Error(404, "Evaluación no encontrada.");
        var (permisos, fallo) = await Autorizar(cab.AlumnoId, requiereRegistro: true);
        if (fallo != null) return fallo;

        if (cab.ResponsableId != UsuarioId && !permisos!.PuedeAnularFinalizadas)
            return Error(403, "No tiene permiso para corregir evaluaciones de otros responsables.");
        if (cab.Estado != EstadoEvaluacionPed.Finalizada || cab.SustituidaPorId != null)
            return Error(409, "Solo se corrige la versión vigente de una evaluación finalizada.");
        if (await repo.TieneRevisionAbierta(id))
            return Error(409, "Ya existe una revisión en borrador para esta evaluación.");

        var original = (await repo.GetDetalle(id, UsuarioId))!;
        int? inicialId = null;
        if (cab.Tipo == TipoEvaluacionPed.Posterior && cab.EvaluacionInicialId is { } ini)
            inicialId = (await repo.GetVigente(ini))?.Id ?? ini;

        var copia = new GuardarEvaluacionRequest
        {
            AlumnoId = original.AlumnoId,
            FechaAplicacion = original.FechaAplicacion,
            HoraAplicacion = original.HoraAplicacion,
            EvaluacionInicialId = inicialId,
            AreaIds = original.AreaIds,
            ContextoAplicacion = original.ContextoAplicacion,
            ApoyosUtilizados = original.ApoyosUtilizados,
            Observaciones = original.Observaciones,
            JustificacionParcial = original.JustificacionParcial,
            ActividadIds = original.Actividades.Select(a => a.AsignacionId).ToList(),
            Respuestas = original.Respuestas
        };

        try
        {
            var nuevoId = await repo.Crear(cab.AlumnoId, cab.InstrumentoId, cab.Tipo, copia, UsuarioId, Rol, revisionDeId: id);
            return StatusCode(201, ApiResponse<object>.Created(new { id = nuevoId, version = 1 }));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Error(409, "Ya existe una revisión en borrador para esta evaluación.");
        }
    }

    // ── Comparación ──────────────────────────────────────────────────────────

    /// <summary>Compara una evaluación posterior con su inicial (versión vigente).</summary>
    [HttpGet("evaluaciones/{posteriorId:int}/comparacion")]
    public async Task<IActionResult> GetComparacion(int posteriorId)
    {
        var cab = await repo.GetCabecera(posteriorId);
        if (cab == null) return Error(404, "Evaluación no encontrada.");
        var (_, fallo) = await Autorizar(cab.AlumnoId);
        if (fallo != null) return fallo;

        if (cab.Tipo != TipoEvaluacionPed.Posterior)
            return Error(400, "Solo se comparan evaluaciones posteriores con su inicial.");
        if (cab.Estado != EstadoEvaluacionPed.Finalizada)
            return Error(409, "Solo se comparan evaluaciones finalizadas.");

        var (inicialVigente, errorComparacion) = await ValidarParVigente(cab);
        if (errorComparacion != null) return errorComparacion;

        var instrumento = (await repo.GetInstrumento(cab.InstrumentoId))!;
        var a = (await repo.GetParaComparar(inicialVigente!.Id))!;
        var b = (await repo.GetParaComparar(posteriorId))!;
        var detalleA = (await repo.GetDetalle(inicialVigente.Id, UsuarioId))!;
        var detalleB = (await repo.GetDetalle(posteriorId, UsuarioId))!;
        var (cobertura, areas) = AvanceComparador.Comparar(instrumento, a, b);

        var dto = new ComparacionDto
        {
            Alumno = (await repo.GetAlumnoContexto(cab.AlumnoId)) ?? new AlumnoContextoDto { Id = cab.AlumnoId },
            Instrumento = Resumir(instrumento),
            Inicial = Comparada(detalleA),
            Posterior = Comparada(detalleB),
            NotaRevision = inicialVigente.Id != cab.EvaluacionInicialId
                ? $"La evaluación inicial #{cab.EvaluacionInicialId} fue corregida; se usa su revisión vigente #{inicialVigente.Id}."
                : null,
            Cobertura = cobertura,
            Areas = areas,
            Interpretaciones = (await repo.GetInterpretaciones(posteriorId)).ToList(),
            ActividadesRelacionadas = await repo.GetActividadesRelacionadas([inicialVigente.Id, posteriorId]),
            AvisoValidacion = AvisoValidacion(instrumento)
        };
        return Ok(ApiResponse<ComparacionDto>.Ok(dto));
    }

    private async Task<(EvaluacionCabeceraDto? Inicial, IActionResult? Error)> ValidarParVigente(EvaluacionCabeceraDto posterior)
    {
        var inicial = posterior.EvaluacionInicialId is { } inicialId ? await repo.GetVigente(inicialId) : null;
        var error = EvaluacionPedagogicaReglas
            .ValidarReferenciaInicial(inicial, posterior.AlumnoId, posterior.FechaAplicacion, posterior.HoraAplicacion)
            .FirstOrDefault();
        if (error != default)
            return (null, Error(409, error.Mensaje, new() { [error.Campo] = error.Mensaje }));
        if (inicial!.InstrumentoId != posterior.InstrumentoId)
            return (null, Error(409, "Las evaluaciones usan instrumentos o versiones distintas y no son comparables."));

        return (inicial, null);
    }

    [HttpPost("evaluaciones/{posteriorId:int}/interpretaciones")]
    public async Task<IActionResult> AgregarInterpretacion(int posteriorId, [FromBody] InterpretacionRequest req)
    {
        var cab = await repo.GetCabecera(posteriorId);
        if (cab == null) return Error(404, "Evaluación no encontrada.");
        var (_, fallo) = await Autorizar(cab.AlumnoId, requiereRegistro: true);
        if (fallo != null) return fallo;

        if (cab.Tipo != TipoEvaluacionPed.Posterior || cab.Estado != EstadoEvaluacionPed.Finalizada)
            return Error(409, "La interpretación se registra sobre una evaluación posterior finalizada.");
        if (cab.SustituidaPorId != null)
            return Error(409, "Registre la interpretación sobre la versión vigente de la evaluación posterior.");
        var (_, errorComparacion) = await ValidarParVigente(cab);
        if (errorComparacion != null) return errorComparacion;

        if (string.IsNullOrWhiteSpace(req.Texto))
            return Error(400, "Escriba la interpretación.", new() { ["texto"] = "Escriba la interpretación pedagógica." });
        if (req.Texto.Length > EvaluacionPedagogicaReglas.MaxTexto)
            return Error(400, "Texto demasiado largo.", new() { ["texto"] = $"Máximo {EvaluacionPedagogicaReglas.MaxTexto} caracteres." });

        var id = await repo.AgregarInterpretacion(posteriorId, req.Texto, UsuarioId, Rol);
        return StatusCode(201, ApiResponse<object>.Created(new { id }));
    }

    // ── Auxiliares ───────────────────────────────────────────────────────────

    private Guid UsuarioId => acceso.UsuarioId(User) ?? Guid.Empty;
    private bool PuedeVerInstrumentos => acceso.TieneAlgunPerfil(User) || acceso.PuedeGestionarInstrumentos(User);
    private string Rol => acceso.RolPrincipal(User);

    /// <summary>
    /// Verifica identidad, perfil y alcance sobre el alumno. Un alumno fuera de alcance (o
    /// inexistente) responde 403 igual, para no revelar qué ids existen.
    /// </summary>
    private async Task<(PermisosAvanceDto? Permisos, IActionResult? Fallo)> Autorizar(Guid alumnoId, bool requiereRegistro = false)
    {
        if (acceso.UsuarioId(User) == null) return (null, Unauthorized());
        if (!acceso.TieneAlgunPerfil(User)) return (null, Error(403, "Su perfil no tiene acceso a evaluaciones y avance."));

        var permisos = await acceso.PermisosSobreAlumno(User, alumnoId);
        if (!permisos.PuedeConsultar) return (null, Error(403, "No tiene acceso a este alumno."));
        if (requiereRegistro && !permisos.PuedeRegistrar)
            return (null, Error(403, "Su perfil puede consultar, pero no registrar ni modificar evaluaciones."));
        return (permisos, null);
    }

    private async Task ValidarActividades(GuardarEvaluacionRequest req, Guid alumnoId, Dictionary<string, string> errores)
    {
        if (req.ActividadIds.Count == 0) return;
        var validas = await repo.FiltrarAsignacionesDelAlumno(alumnoId, req.ActividadIds);
        if (req.ActividadIds.Distinct().Any(a => !validas.Contains(a)))
            errores["actividadIds"] = "Hay actividades que no están asignadas a este alumno.";
    }

    private async Task<IActionResult> Responder(ResultadoEscritura resultado, int id) => resultado switch
    {
        ResultadoEscritura.Ok => Ok(ApiResponse<object>.Ok(new { id, version = (await repo.GetCabecera(id))!.Version })),
        ResultadoEscritura.NoEncontrada => Error(404, "Evaluación no encontrada."),
        ResultadoEscritura.Conflicto => Error(409, "Otra persona guardó cambios en esta evaluación. Recárguela para no perder información."),
        _ => Error(409, "El estado actual de la evaluación no permite esta acción.")
    };

    private ObjectResult Error(int status, string mensaje, Dictionary<string, string>? errores = null) =>
        StatusCode(status, new ApiErrorDto
        {
            StatusCode = status,
            Message = mensaje,
            IntOpCode = $"CL_{status}",
            Errores = errores ?? []
        });

    internal static InstrumentoResumenDto Resumir(InstrumentoDto i) => new()
    {
        Id = i.Id,
        Clave = i.Clave,
        Nombre = i.Nombre,
        Version = i.Version,
        Descripcion = i.Descripcion,
        EstadoValidacion = i.EstadoValidacion,
        NotaValidacion = i.NotaValidacion,
        EsDemostracion = i.EsDemostracion,
        Disponible = i.Disponible
    };

    private static EvaluacionComparadaDto Comparada(EvaluacionDetalleDto d) => new()
    {
        Id = d.Id,
        FechaAplicacion = d.FechaAplicacion,
        HoraAplicacion = d.HoraAplicacion,
        ResponsableNombre = d.ResponsableNombre,
        ResponsableRol = d.ResponsableRol,
        ContextoAplicacion = d.ContextoAplicacion,
        ApoyosUtilizados = d.ApoyosUtilizados,
        Observaciones = d.Observaciones,
        EsParcial = d.EsParcial,
        JustificacionParcial = d.JustificacionParcial
    };

    internal static string? AvisoValidacion(InstrumentoDto i)
    {
        if (i.EsDemostracion)
            return "Instrumento de DEMOSTRACIÓN: sus indicadores y escalas no son un instrumento oficial y los resultados no deben usarse para decisiones pedagógicas.";
        if (i.EstadoValidacion != "VALIDADO")
            return "Este instrumento y sus criterios de comparación están pendientes de validación pedagógica por USEBEQ.";
        return null;
    }
}
