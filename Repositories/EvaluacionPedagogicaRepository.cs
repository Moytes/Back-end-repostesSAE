using System.Data;
using System.Text.Json;
using Back_end_RepostesSAE.Models.Dto;
using Back_end_RepostesSAE.Services;
using Dapper;
using Npgsql;

namespace Back_end_RepostesSAE.Repositories;

/// <summary>Regla de negocio que solo puede verificarse dentro de la transacción.</summary>
public sealed class ReglaEvaluacionException(string campo, string mensaje) : Exception(mensaje)
{
    public string Campo { get; } = campo;
}

public sealed class EvaluacionPedagogicaRepository(IConfiguration configuration) : IEvaluacionPedagogicaRepository
{
    private readonly string _connectionString =
        configuration.GetConnectionString("ReportsDb")
        ?? throw new InvalidOperationException("Connection string 'ReportsDb' is not configured.");

    private const string NombreUsuarioSql =
        "TRIM(CONCAT(u.name, ' ', u.father_last_name, ' ', COALESCE(u.mother_last_name, '')))";

    private const string CabeceraSelect = """
        SELECT e.id AS Id, e.alumno_id AS AlumnoId, e.instrumento_id AS InstrumentoId, e.tipo AS Tipo,
               e.estado AS Estado, e.fecha_aplicacion AS FechaAplicacion, e.hora_aplicacion AS HoraAplicacion,
               e.evaluacion_inicial_id AS EvaluacionInicialId, e.revision_de_id AS RevisionDeId,
               e.sustituida_por_id AS SustituidaPorId, e.responsable_id AS ResponsableId,
               e.responsable_rol AS ResponsableRol, e.contexto_aplicacion AS ContextoAplicacion,
               e.observaciones AS Observaciones, e.es_parcial AS EsParcial,
               e.justificacion_parcial AS JustificacionParcial, e.version AS Version,
               e.creado_en AS CreadoEn, e.finalizado_en AS FinalizadoEn
        FROM ped_evaluaciones e
        """;

    private NpgsqlConnection Conn() => new(_connectionString);

    // ── Alumno ───────────────────────────────────────────────────────────────

    public async Task<AlumnoContextoDto?> GetAlumnoContexto(Guid alumnoId)
    {
        await using var conn = Conn();
        const string sql = """
            SELECT s.id AS Id,
                   TRIM(CONCAT(s.name, ' ', s.father_last_name, ' ', COALESCE(s.mother_last_name, ''))) AS NombreCompleto,
                   enr.escuela_nombre AS EscuelaNombre,
                   enr.grupo AS Grupo
            FROM "student" s
            LEFT JOIN LATERAL (
                SELECT CONCAT(gr.numero, '° ', g.section) AS grupo, sc.name AS escuela_nombre
                FROM "registration" r
                JOIN "group" g ON g.id = r.group_id
                LEFT JOIN "grade" gr ON gr.id = g.grade_id
                LEFT JOIN "school" sc ON sc.id = g.school_id
                WHERE r.student_id = s.id
                ORDER BY r.school_year_id DESC NULLS LAST
                LIMIT 1
            ) enr ON TRUE
            WHERE s.id = @AlumnoId;
            """;
        return await conn.QueryFirstOrDefaultAsync<AlumnoContextoDto>(sql, new { AlumnoId = alumnoId });
    }

    // ── Instrumentos ─────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<InstrumentoResumenDto>> GetInstrumentos(bool soloDisponibles)
    {
        await using var conn = Conn();
        const string sql = """
            SELECT id AS Id, clave AS Clave, nombre AS Nombre, version AS Version, descripcion AS Descripcion,
                   estado_validacion AS EstadoValidacion, nota_validacion AS NotaValidacion,
                   es_demostracion AS EsDemostracion, disponible AS Disponible, validado_en AS ValidadoEn,
                   (SELECT COUNT(*)::int FROM ped_evaluaciones e WHERE e.instrumento_id = ped_instrumentos.id) AS EvaluacionesRegistradas
            FROM ped_instrumentos
            WHERE (NOT @Solo OR (disponible AND estado_validacion <> 'RETIRADO'))
            ORDER BY nombre, clave, version;
            """;
        return (await conn.QueryAsync<InstrumentoResumenDto>(sql, new { Solo = soloDisponibles })).ToList();
    }

    public async Task<InstrumentoDto?> GetInstrumento(int instrumentoId)
    {
        await using var conn = Conn();
        var instrumento = await conn.QueryFirstOrDefaultAsync<InstrumentoDto>("""
            SELECT id AS Id, clave AS Clave, nombre AS Nombre, version AS Version, descripcion AS Descripcion,
                   estado_validacion AS EstadoValidacion, nota_validacion AS NotaValidacion,
                   es_demostracion AS EsDemostracion, disponible AS Disponible
            FROM ped_instrumentos WHERE id = @Id;
            """, new { Id = instrumentoId });
        if (instrumento == null) return null;

        var areas = (await conn.QueryAsync<AreaInstrumentoDto>("""
            SELECT id AS Id, clave AS Clave, nombre AS Nombre, descripcion AS Descripcion, orden AS Orden
            FROM ped_areas WHERE instrumento_id = @Id ORDER BY orden, id;
            """, new { Id = instrumentoId })).ToList();

        var indicadores = (await conn.QueryAsync<IndicadorDto>("""
            SELECT id AS Id, area_id AS AreaId, escala_id AS EscalaId, clave AS Clave,
                   descripcion AS Descripcion, ayuda AS Ayuda, orden AS Orden
            FROM ped_indicadores WHERE instrumento_id = @Id ORDER BY orden, id;
            """, new { Id = instrumentoId })).ToList();

        var escalas = (await conn.QueryAsync<EscalaDto>("""
            SELECT id AS Id, clave AS Clave, nombre AS Nombre, tipo AS Tipo, direccion AS Direccion
            FROM ped_escalas WHERE instrumento_id = @Id ORDER BY id;
            """, new { Id = instrumentoId })).ToList();

        var opciones = (await conn.QueryAsync<OpcionEscalaDto>("""
            SELECT o.escala_id AS EscalaId, o.valor AS Valor, o.etiqueta AS Etiqueta,
                   o.descripcion AS Descripcion, o.orden AS Orden
            FROM ped_escala_opciones o
            JOIN ped_escalas s ON s.id = o.escala_id
            WHERE s.instrumento_id = @Id
            ORDER BY o.escala_id, o.orden;
            """, new { Id = instrumentoId })).ToList();

        var indPorArea = indicadores.GroupBy(i => i.AreaId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var a in areas) a.Indicadores = indPorArea.GetValueOrDefault(a.Id) ?? [];
        var opcPorEscala = opciones.GroupBy(o => o.EscalaId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var s in escalas) s.Opciones = opcPorEscala.GetValueOrDefault(s.Id) ?? [];

        instrumento.Areas = areas;
        instrumento.Escalas = escalas;
        return instrumento;
    }

    public async Task<int> CrearInstrumento(CrearInstrumentoRequest req, Guid usuarioId, string rol)
    {
        await using var conn = Conn();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var id = await conn.ExecuteScalarAsync<int>("""
            INSERT INTO ped_instrumentos (clave, nombre, version, descripcion, estado_validacion, es_demostracion, creado_por)
            VALUES (@Clave, @Nombre, @Version, @Descripcion, 'PENDIENTE', @EsDemostracion, @UsuarioId) RETURNING id;
            """, new
        {
            Clave = req.Clave!.Trim().ToUpperInvariant(),
            Nombre = req.Nombre!.Trim(),
            Version = req.Version!.Trim(),
            Descripcion = Limpiar(req.Descripcion),
            req.EsDemostracion,
            UsuarioId = usuarioId
        }, tx);

        var escalas = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in req.Escalas)
        {
            var escalaId = await conn.ExecuteScalarAsync<int>("""
                INSERT INTO ped_escalas (instrumento_id, clave, nombre, tipo, direccion)
                VALUES (@Id, @Clave, @Nombre, @Tipo, @Direccion) RETURNING id;
                """, new
            {
                Id = id,
                Clave = s.Clave!.Trim().ToUpperInvariant(),
                Nombre = s.Nombre!.Trim(),
                Tipo = s.Tipo!.Trim().ToUpperInvariant(),
                Direccion = string.IsNullOrWhiteSpace(s.Direccion) ? DireccionEscala.SinDireccion : s.Direccion.Trim().ToUpperInvariant()
            }, tx);
            escalas[s.Clave!.Trim()] = escalaId;
            for (var i = 0; i < s.Opciones.Count; i++)
                await conn.ExecuteAsync("""
                    INSERT INTO ped_escala_opciones (escala_id, valor, etiqueta, descripcion, orden)
                    VALUES (@Escala, @Valor, @Etiqueta, @Descripcion, @Orden);
                    """, new
                {
                    Escala = escalaId,
                    s.Opciones[i].Valor,
                    Etiqueta = s.Opciones[i].Etiqueta!.Trim(),
                    Descripcion = Limpiar(s.Opciones[i].Descripcion),
                    Orden = (short)(i + 1)
                }, tx);
        }

        for (var i = 0; i < req.Areas.Count; i++)
        {
            var a = req.Areas[i];
            var areaId = await conn.ExecuteScalarAsync<int>("""
                INSERT INTO ped_areas (instrumento_id, clave, nombre, descripcion, orden)
                VALUES (@Id, @Clave, @Nombre, @Descripcion, @Orden) RETURNING id;
                """, new { Id = id, Clave = a.Clave!.Trim().ToUpperInvariant(), Nombre = a.Nombre!.Trim(), Descripcion = Limpiar(a.Descripcion), Orden = (short)(i + 1) }, tx);
            for (var j = 0; j < a.Indicadores.Count; j++)
            {
                var ind = a.Indicadores[j];
                await conn.ExecuteAsync("""
                    INSERT INTO ped_indicadores (instrumento_id, area_id, escala_id, clave, descripcion, ayuda, orden)
                    VALUES (@Id, @Area, @Escala, @Clave, @Descripcion, @Ayuda, @Orden);
                    """, new
                {
                    Id = id,
                    Area = areaId,
                    Escala = escalas[ind.Escala!.Trim()],
                    Clave = ind.Clave!.Trim().ToUpperInvariant(),
                    Descripcion = ind.Descripcion!.Trim(),
                    Ayuda = Limpiar(ind.Ayuda),
                    Orden = (short)(j + 1)
                }, tx);
            }
        }

        await AuditarInstrumento(conn, tx, id, "CREAR", usuarioId, rol, new { req.EsDemostracion });
        await tx.CommitAsync();
        return id;
    }

    public async Task<bool> ActualizarEstadoInstrumento(int instrumentoId, string estado, string? nota, bool disponible, Guid usuarioId, string rol)
    {
        await using var conn = Conn();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var filas = await conn.ExecuteAsync("""
            UPDATE ped_instrumentos SET
                estado_validacion = @Estado,
                nota_validacion = @Nota,
                disponible = @Disponible,
                validado_en = CASE WHEN @Estado = 'VALIDADO' THEN COALESCE(validado_en, NOW()) ELSE NULL END,
                validado_por = CASE WHEN @Estado = 'VALIDADO' THEN COALESCE(validado_por, @UsuarioId) ELSE NULL END
            WHERE id = @Id;
            """, new { Id = instrumentoId, Estado = estado, Nota = Limpiar(nota), Disponible = disponible, UsuarioId = usuarioId }, tx);
        if (filas == 0) return false;
        await AuditarInstrumento(conn, tx, instrumentoId, "CAMBIAR_ESTADO", usuarioId, rol, new { estado, disponible });
        await tx.CommitAsync();
        return true;
    }

    public async Task<IReadOnlyList<InstrumentoHistorialDto>> GetHistorialInstrumento(int instrumentoId)
    {
        await using var conn = Conn();
        return (await conn.QueryAsync<InstrumentoHistorialDto>($"""
            SELECT h.accion AS Accion, {NombreUsuarioSql} AS UsuarioNombre, h.usuario_rol AS UsuarioRol,
                   h.fecha AS Fecha, h.detalle::text AS Detalle
            FROM ped_instrumento_historial h
            LEFT JOIN "user" u ON u.id = h.usuario_id
            WHERE h.instrumento_id = @Id
            ORDER BY h.fecha DESC, h.id DESC;
            """, new { Id = instrumentoId })).ToList();
    }

    private static Task AuditarInstrumento(NpgsqlConnection conn, NpgsqlTransaction tx, int instrumentoId, string accion,
        Guid usuarioId, string rol, object detalle) =>
        conn.ExecuteAsync("""
            INSERT INTO ped_instrumento_historial (instrumento_id, accion, usuario_id, usuario_rol, detalle)
            VALUES (@Id, @Accion, @UsuarioId, @Rol, CAST(@Detalle AS jsonb));
            """, new { Id = instrumentoId, Accion = accion, UsuarioId = usuarioId, Rol = rol, Detalle = JsonSerializer.Serialize(detalle) }, tx);

    // ── Consultas de evaluaciones ────────────────────────────────────────────

    public async Task<PaginaDto<EvaluacionPedListItemDto>> GetHistorial(Guid alumnoId, FiltroHistorial f, Guid usuarioId)
    {
        await using var conn = Conn();
        var pagina = Math.Max(1, f.Pagina);
        var tamano = Math.Clamp(f.TamanoPagina, 1, 100);

        const string where = """
            WHERE e.alumno_id = @AlumnoId
              AND (@Desde::date IS NULL OR e.fecha_aplicacion >= @Desde::date)
              AND (@Hasta::date IS NULL OR e.fecha_aplicacion <= @Hasta::date)
              AND (@Estado::text IS NULL OR e.estado = @Estado::text)
              AND (@AreaId::int IS NULL OR EXISTS (
                    SELECT 1 FROM ped_evaluacion_areas ea WHERE ea.evaluacion_id = e.id AND ea.area_id = @AreaId::int))
            """;
        var p = new
        {
            AlumnoId = alumnoId,
            f.Desde,
            f.Hasta,
            Estado = string.IsNullOrWhiteSpace(f.Estado) ? null : f.Estado.Trim().ToUpperInvariant(),
            f.AreaId,
            Limite = tamano,
            Offset = (pagina - 1) * tamano,
            UsuarioId = usuarioId
        };

        var total = await conn.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM ped_evaluaciones e {where};", p);
        var items = (await conn.QueryAsync<EvaluacionPedListItemDto>($"""
            SELECT e.id AS Id, e.tipo AS Tipo, e.estado AS Estado, e.fecha_aplicacion AS FechaAplicacion,
                   e.hora_aplicacion AS HoraAplicacion, e.instrumento_id AS InstrumentoId,
                   i.nombre AS InstrumentoNombre, i.version AS InstrumentoVersion,
                   i.es_demostracion AS InstrumentoDemostracion,
                   COALESCE((SELECT array_agg(a.nombre ORDER BY a.orden)
                             FROM ped_evaluacion_areas ea JOIN ped_areas a ON a.id = ea.area_id
                             WHERE ea.evaluacion_id = e.id), ARRAY[]::text[]) AS Areas,
                   e.responsable_id AS ResponsableId, {NombreUsuarioSql} AS ResponsableNombre,
                   e.responsable_rol AS ResponsableRol, e.es_parcial AS EsParcial,
                   e.evaluacion_inicial_id AS EvaluacionInicialId, e.revision_de_id AS RevisionDeId,
                   e.sustituida_por_id AS SustituidaPorId, (e.responsable_id = @UsuarioId) AS EsPropia
            FROM ped_evaluaciones e
            JOIN ped_instrumentos i ON i.id = e.instrumento_id
            LEFT JOIN "user" u ON u.id = e.responsable_id
            {where}
            ORDER BY e.fecha_aplicacion DESC, e.hora_aplicacion DESC NULLS LAST, e.id DESC
            LIMIT @Limite OFFSET @Offset;
            """, p)).ToList();

        return new PaginaDto<EvaluacionPedListItemDto> { Items = items, Total = total, Pagina = pagina, TamanoPagina = tamano };
    }

    public async Task<EvaluacionCabeceraDto?> GetCabecera(int evaluacionId)
    {
        await using var conn = Conn();
        return await conn.QueryFirstOrDefaultAsync<EvaluacionCabeceraDto>(
            $"{CabeceraSelect} WHERE e.id = @Id;", new { Id = evaluacionId });
    }

    public async Task<EvaluacionCabeceraDto?> GetVigente(int evaluacionId)
    {
        await using var conn = Conn();
        // Cadena de revisiones: e → sustituida_por → ... (acotada para evitar ciclos).
        const string sql = """
            WITH RECURSIVE cadena AS (
                SELECT id, sustituida_por_id, 0 AS n FROM ped_evaluaciones WHERE id = @Id
                UNION ALL
                SELECT p.id, p.sustituida_por_id, c.n + 1
                FROM ped_evaluaciones p JOIN cadena c ON p.id = c.sustituida_por_id
                WHERE c.n < 50
            )
            SELECT id FROM cadena ORDER BY n DESC LIMIT 1;
            """;
        var vigenteId = await conn.ExecuteScalarAsync<int?>(sql, new { Id = evaluacionId });
        if (vigenteId == null) return null;
        return await conn.QueryFirstOrDefaultAsync<EvaluacionCabeceraDto>(
            $"{CabeceraSelect} WHERE e.id = @Id;", new { Id = vigenteId });
    }

    public async Task<EvaluacionDetalleDto?> GetDetalle(int evaluacionId, Guid usuarioId)
    {
        await using var conn = Conn();
        var d = await conn.QueryFirstOrDefaultAsync<EvaluacionDetalleDto>($"""
            SELECT e.id AS Id, e.alumno_id AS AlumnoId, e.instrumento_id AS InstrumentoId, e.tipo AS Tipo,
                   e.estado AS Estado, e.fecha_aplicacion AS FechaAplicacion, e.hora_aplicacion AS HoraAplicacion,
                   e.evaluacion_inicial_id AS EvaluacionInicialId, e.revision_de_id AS RevisionDeId,
                   e.sustituida_por_id AS SustituidaPorId, e.responsable_id AS ResponsableId,
                   {NombreUsuarioSql} AS ResponsableNombre, e.responsable_rol AS ResponsableRol,
                   e.contexto_aplicacion AS ContextoAplicacion, e.apoyos_utilizados AS ApoyosUtilizados,
                   e.observaciones AS Observaciones, e.es_parcial AS EsParcial,
                   e.justificacion_parcial AS JustificacionParcial, e.version AS Version,
                   e.creado_en AS CreadoEn, e.actualizado_en AS ActualizadoEn, e.finalizado_en AS FinalizadoEn,
                   e.anulado_en AS AnuladoEn, e.motivo_anulacion AS MotivoAnulacion,
                   (e.responsable_id = @UsuarioId) AS EsPropia
            FROM ped_evaluaciones e
            LEFT JOIN "user" u ON u.id = e.responsable_id
            WHERE e.id = @Id;
            """, new { Id = evaluacionId, UsuarioId = usuarioId });
        if (d == null) return null;

        d.AreaIds = (await conn.QueryAsync<int>(
            "SELECT area_id FROM ped_evaluacion_areas WHERE evaluacion_id = @Id ORDER BY area_id;",
            new { Id = evaluacionId })).ToList();
        d.Respuestas = await GetRespuestas(conn, evaluacionId);
        d.Actividades = await GetActividadesRelacionadas(conn, [evaluacionId]);
        return d;
    }

    public async Task<EvaluacionParaComparar?> GetParaComparar(int evaluacionId)
    {
        await using var conn = Conn();
        var cab = await conn.QueryFirstOrDefaultAsync<EvaluacionCabeceraDto>(
            $"{CabeceraSelect} WHERE e.id = @Id;", new { Id = evaluacionId });
        if (cab == null) return null;
        var areas = (await conn.QueryAsync<int>(
            "SELECT area_id FROM ped_evaluacion_areas WHERE evaluacion_id = @Id;", new { Id = evaluacionId })).ToList();
        return new EvaluacionParaComparar(cab, areas, await GetRespuestas(conn, evaluacionId));
    }

    public async Task<int?> GetIdPorClientRequest(Guid usuarioId, Guid clientRequestId)
    {
        await using var conn = Conn();
        return await conn.ExecuteScalarAsync<int?>(
            "SELECT id FROM ped_evaluaciones WHERE creado_por = @U AND client_request_id = @C;",
            new { U = usuarioId, C = clientRequestId });
    }

    public async Task<int[]> FiltrarAsignacionesDelAlumno(Guid alumnoId, IReadOnlyCollection<int> asignacionIds)
    {
        if (asignacionIds.Count == 0) return [];
        await using var conn = Conn();
        return (await conn.QueryAsync<int>("""
            SELECT DISTINCT aa.asignacion_id FROM asignacion_alumnos aa
            WHERE aa.alumno_id = @AlumnoId AND aa.asignacion_id = ANY(@Ids);
            """, new { AlumnoId = alumnoId, Ids = asignacionIds.Distinct().ToArray() })).ToArray();
    }

    public async Task<IReadOnlyList<ActividadRelacionadaDto>> GetActividadesAlumno(Guid alumnoId)
    {
        await using var conn = Conn();
        return (await conn.QueryAsync<ActividadRelacionadaDto>("""
            SELECT a.id AS AsignacionId, COALESCE(m.titulo, CONCAT('Actividad ', a.id)) AS Titulo,
                   aa.estado AS Estado, a.fecha_asignacion AS FechaAsignacion, aa.fecha_completado AS FechaCompletado
            FROM asignacion_alumnos aa
            JOIN asignaciones a ON a.id = aa.asignacion_id
            LEFT JOIN materiales m ON m.id = a.material_id
            WHERE aa.alumno_id = @AlumnoId
            ORDER BY a.fecha_asignacion DESC;
            """, new { AlumnoId = alumnoId })).ToList();
    }

    // ── Escritura ────────────────────────────────────────────────────────────

    public async Task<int> Crear(Guid alumnoId, int instrumentoId, string tipo, GuardarEvaluacionRequest req,
        Guid usuarioId, string rol, int? revisionDeId = null)
    {
        await using var conn = Conn();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var id = await conn.ExecuteScalarAsync<int?>("""
            INSERT INTO ped_evaluaciones
                (alumno_id, instrumento_id, tipo, estado, fecha_aplicacion, hora_aplicacion, evaluacion_inicial_id,
                 revision_de_id, responsable_id, responsable_rol, contexto_aplicacion, apoyos_utilizados,
                 observaciones, justificacion_parcial, client_request_id, creado_por)
            VALUES
                (@AlumnoId, @InstrumentoId, @Tipo, 'BORRADOR', @Fecha, @Hora, @InicialId,
                 @RevisionDeId, @UsuarioId, @Rol, @Contexto, @Apoyos,
                 @Observaciones, @Justificacion, @ClientRequestId, @UsuarioId)
            ON CONFLICT (creado_por, client_request_id) DO NOTHING
            RETURNING id;
            """, new
        {
            AlumnoId = alumnoId,
            InstrumentoId = instrumentoId,
            Tipo = tipo,
            Fecha = req.FechaAplicacion!.Value,
            Hora = req.HoraAplicacion,
            InicialId = tipo == TipoEvaluacionPed.Posterior ? req.EvaluacionInicialId : null,
            RevisionDeId = revisionDeId,
            UsuarioId = usuarioId,
            Rol = rol,
            Contexto = Limpiar(req.ContextoAplicacion),
            Apoyos = Limpiar(req.ApoyosUtilizados),
            Observaciones = Limpiar(req.Observaciones),
            Justificacion = Limpiar(req.JustificacionParcial),
            req.ClientRequestId
        }, tx);

        if (id == null)
        {
            // Envío duplicado (mismo clientRequestId): se devuelve la evaluación ya creada.
            await tx.RollbackAsync();
            return (await GetIdPorClientRequest(usuarioId, req.ClientRequestId!.Value))!.Value;
        }

        await ReemplazarDetalle(conn, tx, id.Value, instrumentoId, req);
        await Auditar(conn, tx, id.Value, revisionDeId == null ? "CREAR_BORRADOR" : "CREAR_REVISION", usuarioId, rol,
            new { tipo, instrumentoId, revisionDeId });
        await tx.CommitAsync();
        return id.Value;
    }

    public async Task<ResultadoEscritura> ActualizarBorrador(int evaluacionId, int version, GuardarEvaluacionRequest req,
        Guid usuarioId, string rol)
    {
        await using var conn = Conn();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var actual = await Bloquear(conn, tx, evaluacionId);
        if (actual == null) return ResultadoEscritura.NoEncontrada;
        if (actual.Estado != EstadoEvaluacionPed.Borrador) return ResultadoEscritura.EstadoInvalido;
        if (actual.Version != version) return ResultadoEscritura.Conflicto;

        await conn.ExecuteAsync("""
            UPDATE ped_evaluaciones SET
                fecha_aplicacion = @Fecha, hora_aplicacion = @Hora, evaluacion_inicial_id = @InicialId,
                contexto_aplicacion = @Contexto, apoyos_utilizados = @Apoyos, observaciones = @Observaciones,
                justificacion_parcial = @Justificacion, version = version + 1,
                actualizado_por = @UsuarioId, actualizado_en = NOW()
            WHERE id = @Id;
            """, new
        {
            Id = evaluacionId,
            Fecha = req.FechaAplicacion!.Value,
            Hora = req.HoraAplicacion,
            InicialId = actual.Tipo == TipoEvaluacionPed.Posterior ? req.EvaluacionInicialId : null,
            Contexto = Limpiar(req.ContextoAplicacion),
            Apoyos = Limpiar(req.ApoyosUtilizados),
            Observaciones = Limpiar(req.Observaciones),
            Justificacion = Limpiar(req.JustificacionParcial),
            UsuarioId = usuarioId
        }, tx);

        await ReemplazarDetalle(conn, tx, evaluacionId, actual.InstrumentoId, req);
        await Auditar(conn, tx, evaluacionId, "ACTUALIZAR_BORRADOR", usuarioId, rol, new { version = version + 1 });
        await tx.CommitAsync();
        return ResultadoEscritura.Ok;
    }

    public async Task<ResultadoEscritura> Finalizar(int evaluacionId, int version, bool esParcial, Guid usuarioId, string rol)
    {
        await using var conn = Conn();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted);

        var actual = await Bloquear(conn, tx, evaluacionId);
        if (actual == null) return ResultadoEscritura.NoEncontrada;
        if (actual.Estado != EstadoEvaluacionPed.Borrador) return ResultadoEscritura.EstadoInvalido;
        if (actual.Version != version) return ResultadoEscritura.Conflicto;

        // La inicial referenciada debe seguir finalizada y vigente al momento de finalizar.
        if (actual.Tipo == TipoEvaluacionPed.Posterior)
        {
            var inicial = await conn.QueryFirstOrDefaultAsync<EvaluacionCabeceraDto>(
                $"{CabeceraSelect} WHERE e.id = @Id FOR SHARE;", new { Id = actual.EvaluacionInicialId }, tx);
            var error = EvaluacionPedagogicaReglas
                .ValidarReferenciaInicial(inicial, actual.AlumnoId, actual.FechaAplicacion, actual.HoraAplicacion)
                .FirstOrDefault();
            if (error != default) throw new ReglaEvaluacionException(error.Campo, error.Mensaje);
        }

        // Si es una revisión, la original queda sustituida en la misma transacción.
        if (actual.RevisionDeId is { } originalId)
        {
            var original = await Bloquear(conn, tx, originalId);
            if (original == null || original.Estado != EstadoEvaluacionPed.Finalizada || original.SustituidaPorId != null)
                throw new ReglaEvaluacionException("revisionDeId",
                    "La evaluación original ya no puede corregirse (fue anulada o ya tiene otra revisión).");
            await conn.ExecuteAsync(
                "UPDATE ped_evaluaciones SET sustituida_por_id = @Rev, version = version + 1 WHERE id = @Id;",
                new { Rev = evaluacionId, Id = originalId }, tx);
            await Auditar(conn, tx, originalId, "SUSTITUIR_POR_REVISION", usuarioId, rol, new { revisionId = evaluacionId });
        }

        await conn.ExecuteAsync("""
            UPDATE ped_evaluaciones SET
                estado = 'FINALIZADA', es_parcial = @EsParcial, version = version + 1,
                finalizado_por = @UsuarioId, finalizado_en = NOW()
            WHERE id = @Id;
            """, new { Id = evaluacionId, EsParcial = esParcial, UsuarioId = usuarioId }, tx);
        await Auditar(conn, tx, evaluacionId, "FINALIZAR", usuarioId, rol, new { esParcial });
        await tx.CommitAsync();
        return ResultadoEscritura.Ok;
    }

    public async Task<ResultadoEscritura> Anular(int evaluacionId, int version, string motivo, Guid usuarioId, string rol)
    {
        await using var conn = Conn();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var actual = await Bloquear(conn, tx, evaluacionId);
        if (actual == null) return ResultadoEscritura.NoEncontrada;
        if (actual.Estado == EstadoEvaluacionPed.Anulada) return ResultadoEscritura.EstadoInvalido;
        if (actual.Version != version) return ResultadoEscritura.Conflicto;

        await conn.ExecuteAsync("""
            UPDATE ped_evaluaciones SET
                estado = 'ANULADA', motivo_anulacion = @Motivo, anulado_por = @UsuarioId, anulado_en = NOW(),
                version = version + 1
            WHERE id = @Id;
            """, new { Id = evaluacionId, Motivo = motivo.Trim(), UsuarioId = usuarioId }, tx);
        // El motivo puede contener datos del alumno: no se copia a la auditoría.
        await Auditar(conn, tx, evaluacionId, "ANULAR", usuarioId, rol, new { estadoAnterior = actual.Estado });
        await tx.CommitAsync();
        return ResultadoEscritura.Ok;
    }

    public async Task<bool> TieneRevisionAbierta(int evaluacionId)
    {
        await using var conn = Conn();
        return await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM ped_evaluaciones WHERE revision_de_id = @Id AND estado = 'BORRADOR');",
            new { Id = evaluacionId });
    }

    // ── Pares, interpretaciones, resumen ─────────────────────────────────────

    public async Task<IReadOnlyList<EvaluacionPedListItemDto>> GetInicialesVigentes(Guid alumnoId, Guid usuarioId)
    {
        await using var conn = Conn();
        return (await conn.QueryAsync<EvaluacionPedListItemDto>($"""
            SELECT e.id AS Id, e.tipo AS Tipo, e.estado AS Estado, e.fecha_aplicacion AS FechaAplicacion,
                   e.hora_aplicacion AS HoraAplicacion, e.instrumento_id AS InstrumentoId,
                   i.nombre AS InstrumentoNombre, i.version AS InstrumentoVersion,
                   i.es_demostracion AS InstrumentoDemostracion,
                   COALESCE((SELECT array_agg(a.nombre ORDER BY a.orden)
                             FROM ped_evaluacion_areas ea JOIN ped_areas a ON a.id = ea.area_id
                             WHERE ea.evaluacion_id = e.id), ARRAY[]::text[]) AS Areas,
                   e.responsable_id AS ResponsableId, {NombreUsuarioSql} AS ResponsableNombre,
                   e.responsable_rol AS ResponsableRol, e.es_parcial AS EsParcial,
                   (e.responsable_id = @UsuarioId) AS EsPropia
            FROM ped_evaluaciones e
            JOIN ped_instrumentos i ON i.id = e.instrumento_id
            LEFT JOIN "user" u ON u.id = e.responsable_id
            WHERE e.alumno_id = @AlumnoId AND e.tipo = 'INICIAL' AND e.estado = 'FINALIZADA'
              AND e.sustituida_por_id IS NULL
            ORDER BY e.fecha_aplicacion DESC, e.id DESC;
            """, new { AlumnoId = alumnoId, UsuarioId = usuarioId })).ToList();
    }

    public async Task<IReadOnlyList<ParComparableDto>> GetPares(Guid alumnoId)
    {
        await using var conn = Conn();
        // Posterior vigente y finalizada + la versión vigente de su inicial (siguiendo revisiones).
        const string sql = """
            WITH RECURSIVE vig AS (
                SELECT e.id AS origen, e.id AS actual, e.sustituida_por_id AS sig, 0 AS n
                FROM ped_evaluaciones e
                WHERE e.alumno_id = @AlumnoId AND e.tipo = 'INICIAL'
                UNION ALL
                SELECT v.origen, p.id, p.sustituida_por_id, v.n + 1
                FROM vig v JOIN ped_evaluaciones p ON p.id = v.sig
                WHERE v.n < 50
            ),
            inicial_vigente AS (
                SELECT DISTINCT ON (origen) origen, actual FROM vig ORDER BY origen, n DESC
            )
            SELECT ini.id AS InicialId, ini.fecha_aplicacion AS InicialFecha,
                   pos.id AS PosteriorId, pos.fecha_aplicacion AS PosteriorFecha,
                   pos.instrumento_id AS InstrumentoId, i.nombre AS InstrumentoNombre, i.version AS InstrumentoVersion
            FROM ped_evaluaciones pos
            JOIN inicial_vigente iv ON iv.origen = pos.evaluacion_inicial_id
            JOIN ped_evaluaciones ini ON ini.id = iv.actual
            JOIN ped_instrumentos i ON i.id = pos.instrumento_id
            WHERE pos.alumno_id = @AlumnoId AND pos.tipo = 'POSTERIOR'
              AND pos.estado = 'FINALIZADA' AND pos.sustituida_por_id IS NULL
              AND ini.estado = 'FINALIZADA' AND ini.instrumento_id = pos.instrumento_id
              AND ini.alumno_id = pos.alumno_id AND ini.tipo = 'INICIAL' AND ini.sustituida_por_id IS NULL
              AND (pos.fecha_aplicacion > ini.fecha_aplicacion
                   OR (pos.fecha_aplicacion = ini.fecha_aplicacion
                       AND (pos.hora_aplicacion IS NULL OR ini.hora_aplicacion IS NULL
                            OR pos.hora_aplicacion > ini.hora_aplicacion)))
            ORDER BY pos.fecha_aplicacion DESC, pos.hora_aplicacion DESC NULLS LAST, pos.id DESC;
            """;
        return (await conn.QueryAsync<ParComparableDto>(sql, new { AlumnoId = alumnoId })).ToList();
    }

    public async Task<IReadOnlyList<InterpretacionDto>> GetInterpretaciones(int evaluacionPosteriorId)
    {
        await using var conn = Conn();
        return (await conn.QueryAsync<InterpretacionDto>($"""
            SELECT p.id AS Id, p.texto AS Texto, p.autor_id AS AutorId, {NombreUsuarioSql} AS AutorNombre,
                   p.autor_rol AS AutorRol, p.creado_en AS CreadoEn
            FROM ped_interpretaciones p
            LEFT JOIN "user" u ON u.id = p.autor_id
            WHERE p.evaluacion_posterior_id = @Id
            ORDER BY p.creado_en DESC, p.id DESC;
            """, new { Id = evaluacionPosteriorId })).ToList();
    }

    public async Task<int> AgregarInterpretacion(int evaluacionPosteriorId, string texto, Guid usuarioId, string rol)
    {
        await using var conn = Conn();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var id = await conn.ExecuteScalarAsync<int>("""
            INSERT INTO ped_interpretaciones (evaluacion_posterior_id, texto, autor_id, autor_rol)
            VALUES (@Id, @Texto, @UsuarioId, @Rol) RETURNING id;
            """, new { Id = evaluacionPosteriorId, Texto = texto.Trim(), UsuarioId = usuarioId, Rol = rol }, tx);
        await Auditar(conn, tx, evaluacionPosteriorId, "AGREGAR_INTERPRETACION", usuarioId, rol, new { interpretacionId = id });
        await tx.CommitAsync();
        return id;
    }

    public async Task<CumplimientoActividadesDto> GetCumplimiento(Guid alumnoId)
    {
        await using var conn = Conn();
        return await conn.QueryFirstAsync<CumplimientoActividadesDto>("""
            SELECT COUNT(*)::int AS Asignadas,
                   COUNT(*) FILTER (WHERE aa.estado = 'PENDIENTE')::int   AS Pendientes,
                   COUNT(*) FILTER (WHERE aa.estado = 'EN_PROGRESO')::int AS EnProgreso,
                   COUNT(*) FILTER (WHERE aa.estado = 'COMPLETADO')::int  AS Completadas,
                   COUNT(*) FILTER (WHERE aa.estado = 'EVALUADO')::int    AS Evaluadas
            FROM asignacion_alumnos aa
            WHERE aa.alumno_id = @AlumnoId;
            """, new { AlumnoId = alumnoId });
    }

    public async Task<(int Finalizadas, int Borradores)> GetConteos(Guid alumnoId)
    {
        await using var conn = Conn();
        var r = await conn.QueryFirstAsync<(int, int)>("""
            SELECT COUNT(*) FILTER (WHERE estado = 'FINALIZADA' AND sustituida_por_id IS NULL)::int,
                   COUNT(*) FILTER (WHERE estado = 'BORRADOR')::int
            FROM ped_evaluaciones WHERE alumno_id = @AlumnoId;
            """, new { AlumnoId = alumnoId });
        return r;
    }

    // ── Auxiliares ───────────────────────────────────────────────────────────

    private static async Task<EvaluacionCabeceraDto?> Bloquear(NpgsqlConnection conn, NpgsqlTransaction tx, int id) =>
        await conn.QueryFirstOrDefaultAsync<EvaluacionCabeceraDto>(
            $"{CabeceraSelect} WHERE e.id = @Id FOR UPDATE;", new { Id = id }, tx);

    private static async Task<List<RespuestaDto>> GetRespuestas(NpgsqlConnection conn, int evaluacionId) =>
        (await conn.QueryAsync<RespuestaDto>("""
            SELECT indicador_id AS IndicadorId, valor AS Valor, no_evaluado AS NoEvaluado,
                   observacion AS Observacion, evidencia AS Evidencia
            FROM ped_respuestas WHERE evaluacion_id = @Id ORDER BY indicador_id;
            """, new { Id = evaluacionId })).ToList();

    public async Task<List<ActividadRelacionadaDto>> GetActividadesRelacionadas(int[] evaluacionIds)
    {
        await using var conn = Conn();
        return await GetActividadesRelacionadas(conn, evaluacionIds);
    }

    private static async Task<List<ActividadRelacionadaDto>> GetActividadesRelacionadas(NpgsqlConnection conn, int[] evaluacionIds)
    {
        // Para la relación basta con la tabla propia; los datos de la actividad son opcionales
        // (si la asignación ya no existe en backend-clases se muestra solo el id).
        return (await conn.QueryAsync<ActividadRelacionadaDto>("""
            SELECT DISTINCT ON (ea.asignacion_id)
                   ea.asignacion_id AS AsignacionId,
                   COALESCE(m.titulo, CONCAT('Actividad ', ea.asignacion_id)) AS Titulo,
                   aa.estado AS Estado, a.fecha_asignacion AS FechaAsignacion, aa.fecha_completado AS FechaCompletado
            FROM ped_evaluacion_actividades ea
            JOIN ped_evaluaciones e ON e.id = ea.evaluacion_id
            LEFT JOIN asignaciones a ON a.id = ea.asignacion_id
            LEFT JOIN materiales m ON m.id = a.material_id
            LEFT JOIN asignacion_alumnos aa ON aa.asignacion_id = ea.asignacion_id AND aa.alumno_id = e.alumno_id
            WHERE ea.evaluacion_id = ANY(@Ids)
            ORDER BY ea.asignacion_id;
            """, new { Ids = evaluacionIds })).ToList();
    }

    private static async Task ReemplazarDetalle(NpgsqlConnection conn, NpgsqlTransaction tx, int id, int instrumentoId,
        GuardarEvaluacionRequest req)
    {
        await conn.ExecuteAsync("DELETE FROM ped_respuestas WHERE evaluacion_id = @Id;", new { Id = id }, tx);
        await conn.ExecuteAsync("DELETE FROM ped_evaluacion_areas WHERE evaluacion_id = @Id;", new { Id = id }, tx);
        await conn.ExecuteAsync("DELETE FROM ped_evaluacion_actividades WHERE evaluacion_id = @Id;", new { Id = id }, tx);

        foreach (var areaId in req.AreaIds.Distinct())
            await conn.ExecuteAsync("""
                INSERT INTO ped_evaluacion_areas (evaluacion_id, instrumento_id, area_id) VALUES (@Id, @Instr, @Area);
                """, new { Id = id, Instr = instrumentoId, Area = areaId }, tx);

        foreach (var r in req.Respuestas)
            await conn.ExecuteAsync("""
                INSERT INTO ped_respuestas (evaluacion_id, instrumento_id, indicador_id, valor, no_evaluado, observacion, evidencia)
                VALUES (@Id, @Instr, @Indicador, @Valor, @NoEvaluado, @Observacion, @Evidencia);
                """, new
            {
                Id = id,
                Instr = instrumentoId,
                Indicador = r.IndicadorId,
                Valor = r.NoEvaluado ? null : r.Valor,
                r.NoEvaluado,
                Observacion = Limpiar(r.Observacion),
                Evidencia = Limpiar(r.Evidencia)
            }, tx);

        foreach (var asignacionId in req.ActividadIds.Distinct())
            await conn.ExecuteAsync(
                "INSERT INTO ped_evaluacion_actividades (evaluacion_id, asignacion_id) VALUES (@Id, @A);",
                new { Id = id, A = asignacionId }, tx);
    }

    /// <summary>Bitácora: solo ids, estados y acciones. Nunca respuestas ni textos libres.</summary>
    private static Task Auditar(NpgsqlConnection conn, NpgsqlTransaction tx, int evaluacionId, string accion,
        Guid usuarioId, string rol, object detalle) =>
        conn.ExecuteAsync("""
            INSERT INTO ped_auditoria (evaluacion_id, accion, usuario_id, usuario_rol, detalle)
            VALUES (@Id, @Accion, @UsuarioId, @Rol, CAST(@Detalle AS jsonb));
            """, new { Id = evaluacionId, Accion = accion, UsuarioId = usuarioId, Rol = rol, Detalle = JsonSerializer.Serialize(detalle) }, tx);

    private static string? Limpiar(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
