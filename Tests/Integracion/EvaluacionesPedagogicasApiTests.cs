using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Dapper;
using Npgsql;

namespace Back_end_RepostesSAE.Tests.Integracion;

/// <summary>
/// Pruebas de extremo a extremo: HTTP → controlador → repositorio → PostgreSQL (migración
/// real con sus restricciones y triggers).
/// </summary>
[Collection("PostgresIntegration")]
public sealed class EvaluacionesPedagogicasApiTests(BaseDatosFixture f) : IClassFixture<BaseDatosFixture>
{
    private const string Base = "/api/evaluaciones-pedagogicas";
    private static readonly string Hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6)).ToString("yyyy-MM-dd");
    private static string Dias(int d) => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6)).AddDays(d).ToString("yyyy-MM-dd");

    // ── Auxiliares ───────────────────────────────────────────────────────────

    private async Task<(int Lectura, int Matematicas, Dictionary<string, int> Ind)> Estructura()
    {
        var r = await f.Cliente(f.Docente, "DOCENTE").GetFromJsonAsync<JsonNode>($"{Base}/instrumentos/{f.InstrumentoDemoId}");
        var areas = r!["data"]!["areas"]!.AsArray();
        var ind = areas.SelectMany(a => a!["indicadores"]!.AsArray())
            .ToDictionary(i => (string)i!["clave"]!, i => (int)i!["id"]!);
        return ((int)areas[0]!["id"]!, (int)areas[1]!["id"]!, ind);
    }

    private static async Task<JsonNode> Json(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonNode>())!;

    private async Task<(int Id, int Version)> CrearInicial(HttpClient c, Guid alumno, object[] respuestas, int[]? areas = null, string? fecha = null, object[]? actividades = null)
    {
        var (lec, _, _) = await Estructura();
        var r = await c.PostAsJsonAsync($"{Base}/evaluaciones", new
        {
            clientRequestId = Guid.NewGuid(),
            alumnoId = alumno,
            instrumentoId = f.InstrumentoDemoId,
            tipo = "INICIAL",
            fechaAplicacion = fecha ?? Dias(-20),
            areaIds = areas ?? [lec],
            respuestas,
            actividadIds = actividades ?? []
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var d = (await Json(r))["data"]!;
        return ((int)d["id"]!, (int)d["version"]!);
    }

    private static async Task<HttpResponseMessage> Finalizar(HttpClient c, int id, int version) =>
        await c.PostAsJsonAsync($"{Base}/evaluaciones/{id}/finalizar", new { version });

    private async Task<int> InicialFinalizadaLectura(HttpClient c, Guid alumno, int l1 = 1, int l2 = 1, int l3 = 0)
    {
        var (_, _, ind) = await Estructura();
        var (id, v) = await CrearInicial(c, alumno, [
            new { indicadorId = ind["LEC-01"], valor = l1 },
            new { indicadorId = ind["LEC-02"], valor = l2 },
            new { indicadorId = ind["LEC-03"], valor = l3 }]);
        Assert.Equal(HttpStatusCode.OK, (await Finalizar(c, id, v)).StatusCode);
        return id;
    }

    // ── Borradores, finalización, concurrencia ───────────────────────────────

    [PostgresFact]
    public async Task Crea_guarda_y_continua_borrador_con_control_de_version()
    {
        var c = f.Cliente(f.Docente, "DOCENTE");
        var (lec, _, ind) = await Estructura();
        var (id, v) = await CrearInicial(c, f.Alumno, [new { indicadorId = ind["LEC-01"], valor = 2 }]);

        var detalle = await Json(await c.GetAsync($"{Base}/evaluaciones/{id}"));
        Assert.Equal("BORRADOR", (string)detalle["data"]!["estado"]!);
        Assert.Single(detalle["data"]!["respuestas"]!.AsArray());

        var cuerpo = new
        {
            version = v,
            fechaAplicacion = Dias(-20),
            areaIds = new[] { lec },
            respuestas = new object[] { new { indicadorId = ind["LEC-01"], valor = 3 }, new { indicadorId = ind["LEC-02"], noEvaluado = true } }
        };
        var ok = await c.PutAsJsonAsync($"{Base}/evaluaciones/{id}", cuerpo);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(v + 1, (int)(await Json(ok))["data"]!["version"]!);

        // Mismo cuerpo con la versión vieja: conflicto de edición.
        var conflicto = await c.PutAsJsonAsync($"{Base}/evaluaciones/{id}", cuerpo);
        Assert.Equal(HttpStatusCode.Conflict, conflicto.StatusCode);
    }

    [PostgresFact]
    public async Task Reenvio_con_mismo_clientRequestId_no_duplica()
    {
        var c = f.Cliente(f.Docente, "DOCENTE");
        var (lec, _, ind) = await Estructura();
        var cuerpo = new
        {
            clientRequestId = Guid.NewGuid(),
            alumnoId = f.Alumno,
            instrumentoId = f.InstrumentoDemoId,
            tipo = "INICIAL",
            fechaAplicacion = Dias(-3),
            areaIds = new[] { lec },
            respuestas = new object[] { new { indicadorId = ind["LEC-01"], valor = 1 } }
        };
        var r1 = await Json(await c.PostAsJsonAsync($"{Base}/evaluaciones", cuerpo));
        var r2 = await Json(await c.PostAsJsonAsync($"{Base}/evaluaciones", cuerpo));
        Assert.Equal((int)r1["data"]!["id"]!, (int)r2["data"]!["id"]!);
        Assert.True((bool)r2["data"]!["duplicado"]!);
    }

    [PostgresFact]
    public async Task Finalizacion_exige_registro_completo_y_algun_indicador_evaluado()
    {
        var c = f.Cliente(f.Docente, "DOCENTE");
        var (_, _, ind) = await Estructura();

        // Falta registrar indicadores.
        var (id1, v1) = await CrearInicial(c, f.Alumno, [new { indicadorId = ind["LEC-01"], valor = 2 }]);
        var faltan = await Finalizar(c, id1, v1);
        Assert.Equal(HttpStatusCode.BadRequest, faltan.StatusCode);
        Assert.NotNull((await Json(faltan))["errores"]![$"respuestas.{ind["LEC-02"]}"]);

        // Todos «No evaluado».
        var (id2, v2) = await CrearInicial(c, f.Alumno, [
            new { indicadorId = ind["LEC-01"], noEvaluado = true },
            new { indicadorId = ind["LEC-02"], noEvaluado = true },
            new { indicadorId = ind["LEC-03"], noEvaluado = true }]);
        var ninguno = await Finalizar(c, id2, v2);
        Assert.Equal(HttpStatusCode.BadRequest, ninguno.StatusCode);
        Assert.Contains("ningún indicador evaluado", (string)(await Json(ninguno))["errores"]!["respuestas"]!);

        // Parcial sin justificación → rechazo; con justificación → finaliza como parcial.
        var (id3, v3) = await CrearInicial(c, f.Alumno, [
            new { indicadorId = ind["LEC-01"], valor = 2 },
            new { indicadorId = ind["LEC-02"], noEvaluado = true },
            new { indicadorId = ind["LEC-03"], valor = 1 }]);
        var sinJustificar = await Finalizar(c, id3, v3);
        Assert.Equal(HttpStatusCode.BadRequest, sinJustificar.StatusCode);
        Assert.NotNull((await Json(sinJustificar))["errores"]!["justificacionParcial"]);

        var (lec, _, _) = await Estructura();
        var put = await c.PutAsJsonAsync($"{Base}/evaluaciones/{id3}", new
        {
            version = v3,
            fechaAplicacion = Dias(-20),
            areaIds = new[] { lec },
            justificacionParcial = "El alumno se cansó y se suspendió la aplicación.",
            respuestas = new object[] {
                new { indicadorId = ind["LEC-01"], valor = 2 },
                new { indicadorId = ind["LEC-02"], noEvaluado = true },
                new { indicadorId = ind["LEC-03"], valor = 1 } }
        });
        var v3b = (int)(await Json(put))["data"]!["version"]!;
        Assert.Equal(HttpStatusCode.OK, (await Finalizar(c, id3, v3b)).StatusCode);
        var det = await Json(await c.GetAsync($"{Base}/evaluaciones/{id3}"));
        Assert.True((bool)det["data"]!["esParcial"]!);
        Assert.Equal("FINALIZADA", (string)det["data"]!["estado"]!);
    }

    [PostgresFact]
    public async Task Rechaza_fecha_futura_y_tipo_invalido()
    {
        var c = f.Cliente(f.Docente, "DOCENTE");
        var (lec, _, _) = await Estructura();
        var futura = await c.PostAsJsonAsync($"{Base}/evaluaciones", new
        {
            alumnoId = f.Alumno, instrumentoId = f.InstrumentoDemoId, tipo = "INICIAL", fechaAplicacion = Dias(5), areaIds = new[] { lec }
        });
        Assert.Equal(HttpStatusCode.BadRequest, futura.StatusCode);
        Assert.NotNull((await Json(futura))["errores"]!["fechaAplicacion"]);

        var tipo = await c.PostAsJsonAsync($"{Base}/evaluaciones", new
        {
            alumnoId = f.Alumno, instrumentoId = f.InstrumentoDemoId, tipo = "FINAL", fechaAplicacion = Hoy, areaIds = new[] { lec }
        });
        Assert.Equal(HttpStatusCode.BadRequest, tipo.StatusCode);
    }

    [PostgresFact]
    public async Task Rechaza_actividad_no_asignada_al_alumno()
    {
        var c = f.Cliente(f.Docente, "DOCENTE");
        var (lec, _, _) = await Estructura();
        var r = await c.PostAsJsonAsync($"{Base}/evaluaciones", new
        {
            alumnoId = f.Alumno, instrumentoId = f.InstrumentoDemoId, tipo = "INICIAL", fechaAplicacion = Hoy,
            areaIds = new[] { lec }, actividadIds = new[] { 503 } // asignada a otro alumno
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.NotNull((await Json(r))["errores"]!["actividadIds"]);
    }

    // ── Posterior y comparación ──────────────────────────────────────────────

    [PostgresFact]
    public async Task Posterior_valida_referencia_y_compara_respetando_metodologia()
    {
        var c = f.Cliente(f.Docente, "DOCENTE");
        var (lec, mat, ind) = await Estructura();

        // Inicial en borrador: no sirve como referencia.
        var (borrador, _) = await CrearInicial(c, f.Alumno, []);
        var conBorrador = await c.PostAsJsonAsync($"{Base}/evaluaciones", new
        {
            alumnoId = f.Alumno, tipo = "POSTERIOR", evaluacionInicialId = borrador, fechaAplicacion = Hoy, areaIds = new[] { lec }
        });
        Assert.Equal(HttpStatusCode.BadRequest, conBorrador.StatusCode);

        // Inicial finalizada (lectura + matemáticas). MAT-02: menor es mejor.
        var (iniId, iniV) = await CrearInicial(c, f.Alumno, [
            new { indicadorId = ind["LEC-01"], valor = 1 },
            new { indicadorId = ind["LEC-02"], valor = 3 },
            new { indicadorId = ind["LEC-03"], noEvaluado = true },
            new { indicadorId = ind["MAT-01"], valor = 2 },
            new { indicadorId = ind["MAT-02"], valor = 3 }], [lec, mat], actividades: [501]);
        var putJust = await c.PutAsJsonAsync($"{Base}/evaluaciones/{iniId}", new
        {
            version = iniV, fechaAplicacion = Dias(-20), areaIds = new[] { lec, mat }, actividadIds = new[] { 501 },
            justificacionParcial = "LEC-03 no se aplicó por falta de material.",
            respuestas = new object[] {
                new { indicadorId = ind["LEC-01"], valor = 1 }, new { indicadorId = ind["LEC-02"], valor = 3 },
                new { indicadorId = ind["LEC-03"], noEvaluado = true }, new { indicadorId = ind["MAT-01"], valor = 2 },
                new { indicadorId = ind["MAT-02"], valor = 3 } }
        });
        Assert.Equal(HttpStatusCode.OK, (await Finalizar(c, iniId, (int)(await Json(putJust))["data"]!["version"]!)).StatusCode);

        // Referencia a una inicial de otro alumno (creada por el docente del otro grupo).
        var otro = f.Cliente(f.DocenteOtro, "DOCENTE");
        var ajena = await InicialFinalizadaLectura(otro, f.AlumnoOtroGrupo);
        var conAjena = await c.PostAsJsonAsync($"{Base}/evaluaciones", new
        {
            alumnoId = f.Alumno, tipo = "POSTERIOR", evaluacionInicialId = ajena, fechaAplicacion = Hoy, areaIds = new[] { lec }
        });
        Assert.Equal(HttpStatusCode.BadRequest, conAjena.StatusCode);
        Assert.NotNull((await Json(conAjena))["errores"]!["evaluacionInicialId"]);

        // Fecha anterior a la inicial.
        var anterior = await c.PostAsJsonAsync($"{Base}/evaluaciones", new
        {
            alumnoId = f.Alumno, tipo = "POSTERIOR", evaluacionInicialId = iniId, fechaAplicacion = Dias(-25), areaIds = new[] { lec }
        });
        Assert.Equal(HttpStatusCode.BadRequest, anterior.StatusCode);
        Assert.NotNull((await Json(anterior))["errores"]!["fechaAplicacion"]);

        // Pide otro instrumento: incompatible.
        var otroInstr = await c.PostAsJsonAsync($"{Base}/evaluaciones", new
        {
            alumnoId = f.Alumno, tipo = "POSTERIOR", evaluacionInicialId = iniId, instrumentoId = 9999, fechaAplicacion = Hoy, areaIds = new[] { lec }
        });
        Assert.Equal(HttpStatusCode.BadRequest, otroInstr.StatusCode);

        // Posterior válida: solo lectura + matemáticas.
        var post = await c.PostAsJsonAsync($"{Base}/evaluaciones", new
        {
            clientRequestId = Guid.NewGuid(), alumnoId = f.Alumno, tipo = "POSTERIOR", evaluacionInicialId = iniId,
            fechaAplicacion = Hoy, areaIds = new[] { lec, mat },
            respuestas = new object[] {
                new { indicadorId = ind["LEC-01"], valor = 3 },   // ordinal ↑  → avance
                new { indicadorId = ind["LEC-02"], valor = 2 },   // ordinal ↓  → disminución
                new { indicadorId = ind["LEC-03"], valor = 1 },   // inicial no evaluado → insuficiente
                new { indicadorId = ind["MAT-01"], valor = 2 },   // igual      → sin cambio
                new { indicadorId = ind["MAT-02"], valor = 1 } }  // menor es mejor: 3→1 → avance
        });
        Assert.Equal(HttpStatusCode.Created, post.StatusCode);
        var pd = (await Json(post))["data"]!;
        var postId = (int)pd["id"]!;
        Assert.Equal(HttpStatusCode.OK, (await Finalizar(c, postId, (int)pd["version"]!)).StatusCode);

        // Completar actividades NO altera resultados.
        await using (var conn = new NpgsqlConnection(f.Conexion))
            await conn.ExecuteAsync("UPDATE asignacion_alumnos SET estado = 'COMPLETADO' WHERE asignacion_id = 502;");

        var comp = (await Json(await c.GetAsync($"{Base}/evaluaciones/{postId}/comparacion")))["data"]!;
        var filas = comp["areas"]!.AsArray().SelectMany(a => a!["indicadores"]!.AsArray())
            .ToDictionary(i => (string)i!["clave"]!, i => i!);
        Assert.Equal("AVANCE", (string)filas["LEC-01"]["cambio"]!);
        Assert.Equal("DISMINUCION", (string)filas["LEC-02"]["cambio"]!);
        Assert.Equal("INFORMACION_INSUFICIENTE", (string)filas["LEC-03"]["cambio"]!);
        Assert.Equal("SIN_CAMBIO_OBSERVABLE", (string)filas["MAT-01"]["cambio"]!);
        Assert.Equal("AVANCE", (string)filas["MAT-02"]["cambio"]!);
        Assert.Null(filas["LEC-01"]["diferencia"]); // ordinal: sin diferencia numérica
        Assert.Equal(5, (int)comp["cobertura"]!["indicadoresTotales"]!);
        Assert.Equal(4, (int)comp["cobertura"]!["indicadoresComparables"]!);
        Assert.Contains("no demuestran", (string)comp["avisoCausalidad"]!);
        Assert.Contains("DEMOSTRACIÓN", (string)comp["avisoValidacion"]!);
        Assert.Contains(comp["actividadesRelacionadas"]!.AsArray(), a => (int)a!["asignacionId"]! == 501);
        Assert.Null(comp["porcentaje"]); // no se calculan porcentajes

        // Pares y resumen: el cumplimiento de actividades va aparte.
        var pares = (await Json(await c.GetAsync($"{Base}/alumnos/{f.Alumno}/pares")))["data"]!.AsArray();
        Assert.Contains(pares, p => (int)p!["posteriorId"]! == postId && (int)p!["inicialId"]! == iniId);

        var resumen = (await Json(await c.GetAsync($"{Base}/alumnos/{f.Alumno}/resumen")))["data"]!;
        Assert.Equal(2, (int)resumen["cumplimientoActividades"]!["completadas"]!);
        Assert.NotEmpty(resumen["porInstrumento"]!.AsArray());
        Assert.NotNull(resumen["notaSeparacion"]);

        // Interpretación pedagógica (solo se agrega).
        var interp = await c.PostAsJsonAsync($"{Base}/evaluaciones/{postId}/interpretaciones",
            new { texto = "Se observa mayor autonomía en lectura de su nombre." });
        Assert.Equal(HttpStatusCode.Created, interp.StatusCode);
        // USEBEQ consulta pero no interpreta.
        var usebeq = f.Cliente(f.Usebeq, "ADMIN");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await usebeq.PostAsJsonAsync($"{Base}/evaluaciones/{postId}/interpretaciones", new { texto = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await usebeq.GetAsync($"{Base}/evaluaciones/{postId}/comparacion")).StatusCode);
    }

    // ── Protección histórica, revisión y anulación ───────────────────────────

    [PostgresFact]
    public async Task Finalizada_no_se_edita_y_la_correccion_conserva_historial()
    {
        var c = f.Cliente(f.Docente, "DOCENTE");
        var (lec, _, ind) = await Estructura();
        var iniId = await InicialFinalizadaLectura(c, f.Alumno, 1, 1, 0);

        // Edición directa por API → 409.
        var put = await c.PutAsJsonAsync($"{Base}/evaluaciones/{iniId}", new { version = 2, fechaAplicacion = Hoy, areaIds = new[] { lec } });
        Assert.Equal(HttpStatusCode.Conflict, put.StatusCode);

        // Ni siquiera por SQL directo (trigger).
        await using (var conn = new NpgsqlConnection(f.Conexion))
        {
            await Assert.ThrowsAsync<PostgresException>(() =>
                conn.ExecuteAsync("UPDATE ped_evaluaciones SET observaciones = 'x' WHERE id = @Id;", new { Id = iniId }));
            await Assert.ThrowsAsync<PostgresException>(() =>
                conn.ExecuteAsync("UPDATE ped_respuestas SET valor = 4 WHERE evaluacion_id = @Id;", new { Id = iniId }));
            await Assert.ThrowsAsync<PostgresException>(() =>
                conn.ExecuteAsync("DELETE FROM ped_evaluaciones WHERE id = @Id;", new { Id = iniId }));
            // La estructura del instrumento usado tampoco cambia.
            await Assert.ThrowsAsync<PostgresException>(() =>
                conn.ExecuteAsync("UPDATE ped_indicadores SET descripcion = 'otra' WHERE id = @Id;", new { Id = ind["LEC-01"] }));
        }

        // Posterior ligada a la inicial original.
        var post = (await Json(await c.PostAsJsonAsync($"{Base}/evaluaciones", new
        {
            alumnoId = f.Alumno, tipo = "POSTERIOR", evaluacionInicialId = iniId, fechaAplicacion = Dias(-5), areaIds = new[] { lec },
            respuestas = new object[] { new { indicadorId = ind["LEC-01"], valor = 2 }, new { indicadorId = ind["LEC-02"], valor = 2 }, new { indicadorId = ind["LEC-03"], valor = 1 } }
        })))["data"]!;
        Assert.Equal(HttpStatusCode.OK, (await Finalizar(c, (int)post["id"]!, (int)post["version"]!)).StatusCode);

        // Revisión de la inicial: corrige LEC-01 de 1 a 2.
        var rev = await c.PostAsync($"{Base}/evaluaciones/{iniId}/revision", null);
        Assert.Equal(HttpStatusCode.Created, rev.StatusCode);
        var revId = (int)(await Json(rev))["data"]!["id"]!;
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"{Base}/evaluaciones/{iniId}/revision", null)).StatusCode);

        var putRev = await c.PutAsJsonAsync($"{Base}/evaluaciones/{revId}", new
        {
            version = 1, fechaAplicacion = Dias(-20), areaIds = new[] { lec },
            respuestas = new object[] { new { indicadorId = ind["LEC-01"], valor = 2 }, new { indicadorId = ind["LEC-02"], valor = 1 }, new { indicadorId = ind["LEC-03"], valor = 0 } }
        });
        Assert.Equal(HttpStatusCode.OK, (await Finalizar(c, revId, (int)(await Json(putRev))["data"]!["version"]!)).StatusCode);

        var original = (await Json(await c.GetAsync($"{Base}/evaluaciones/{iniId}")))["data"]!;
        Assert.Equal(revId, (int)original["sustituidaPorId"]!);
        Assert.Equal("FINALIZADA", (string)original["estado"]!);
        Assert.Contains(original["respuestas"]!.AsArray(), r => (int)r!["indicadorId"]! == ind["LEC-01"] && (int)r!["valor"]! == 1);

        // La comparación usa la revisión vigente y lo informa.
        var comp = (await Json(await c.GetAsync($"{Base}/evaluaciones/{(int)post["id"]!}/comparacion")))["data"]!;
        Assert.Equal(revId, (int)comp["inicial"]!["id"]!);
        Assert.NotNull(comp["notaRevision"]);
        var lec01 = comp["areas"]!.AsArray().SelectMany(a => a!["indicadores"]!.AsArray()).Single(i => (string)i!["clave"]! == "LEC-01")!;
        Assert.Equal("SIN_CAMBIO_OBSERVABLE", (string)lec01["cambio"]!);

        // Ya no puede usarse la original como referencia de una nueva posterior.
        var conOriginal = await c.PostAsJsonAsync($"{Base}/evaluaciones", new
        {
            alumnoId = f.Alumno, tipo = "POSTERIOR", evaluacionInicialId = iniId, fechaAplicacion = Hoy, areaIds = new[] { lec }
        });
        Assert.Equal(HttpStatusCode.BadRequest, conOriginal.StatusCode);

        // Una corrección de fecha puede dejar la posterior fuera de orden.
        var correccionFecha = await c.PostAsync($"{Base}/evaluaciones/{revId}/revision", null);
        Assert.Equal(HttpStatusCode.Created, correccionFecha.StatusCode);
        var correccionId = (int)(await Json(correccionFecha))["data"]!["id"]!;
        var putFecha = await c.PutAsJsonAsync($"{Base}/evaluaciones/{correccionId}", new
        {
            version = 1, fechaAplicacion = Dias(-1), areaIds = new[] { lec },
            respuestas = new object[] { new { indicadorId = ind["LEC-01"], valor = 2 }, new { indicadorId = ind["LEC-02"], valor = 1 }, new { indicadorId = ind["LEC-03"], valor = 0 } }
        });
        Assert.Equal(HttpStatusCode.OK, (await Finalizar(c, correccionId, (int)(await Json(putFecha))["data"]!["version"]!)).StatusCode);

        var posteriorId = (int)post["id"]!;
        var comparacionInvalida = await c.GetAsync($"{Base}/evaluaciones/{posteriorId}/comparacion");
        Assert.Equal(HttpStatusCode.Conflict, comparacionInvalida.StatusCode);
        Assert.NotNull((await Json(comparacionInvalida))["errores"]!["fechaAplicacion"]);
        var pares = (await Json(await c.GetAsync($"{Base}/alumnos/{f.Alumno}/pares")))["data"]!.AsArray();
        Assert.DoesNotContain(pares, p => (int)p!["posteriorId"]! == posteriorId);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(
            $"{Base}/evaluaciones/{posteriorId}/interpretaciones", new { texto = "Observación pedagógica." })).StatusCode);

        // Auditoría registrada sin respuestas.
        await using var db = new NpgsqlConnection(f.Conexion);
        var acciones = (await db.QueryAsync<string>("SELECT accion FROM ped_auditoria WHERE evaluacion_id = @Id ORDER BY id;", new { Id = iniId })).ToList();
        Assert.Contains("FINALIZAR", acciones);
        Assert.Contains("SUSTITUIR_POR_REVISION", acciones);
    }

    [PostgresFact]
    public async Task Anulacion_exige_permiso_y_motivo_y_conserva_registro()
    {
        var docente = f.Cliente(f.Docente, "DOCENTE");
        var id = await InicialFinalizadaLectura(docente, f.Alumno);
        var version = (int)(await Json(await docente.GetAsync($"{Base}/evaluaciones/{id}")))["data"]!["version"]!;

        var sinMotivo = await docente.PostAsJsonAsync($"{Base}/evaluaciones/{id}/anular", new { version, motivo = "" });
        Assert.Equal(HttpStatusCode.BadRequest, sinMotivo.StatusCode);

        // USEBEQ no anula.
        var usebeq = f.Cliente(f.Usebeq, "ADMIN");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await usebeq.PostAsJsonAsync($"{Base}/evaluaciones/{id}/anular", new { version, motivo = "Motivo suficientemente largo" })).StatusCode);

        // El especialista (con permiso de anular finalizadas) sí, con motivo.
        var esp = f.Cliente(f.Especialista, "ESPECIALISTA");
        var ok = await esp.PostAsJsonAsync($"{Base}/evaluaciones/{id}/anular", new { version, motivo = "Se aplicó al alumno equivocado por error." });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        var det = (await Json(await docente.GetAsync($"{Base}/evaluaciones/{id}")))["data"]!;
        Assert.Equal("ANULADA", (string)det["estado"]!);
        Assert.NotNull(det["motivoAnulacion"]);
        Assert.NotEmpty(det["respuestas"]!.AsArray());

        var historial = (await Json(await docente.GetAsync($"{Base}/alumnos/{f.Alumno}/evaluaciones?estado=ANULADA")))["data"]!;
        Assert.Contains(historial["items"]!.AsArray(), e => (int)e!["id"]! == id);
    }

    [PostgresFact]
    public async Task Docente_no_anula_finalizada_de_otro_responsable()
    {
        var esp = f.Cliente(f.Especialista, "ESPECIALISTA");
        var id = await InicialFinalizadaLectura(esp, f.Alumno);
        var version = (int)(await Json(await esp.GetAsync($"{Base}/evaluaciones/{id}")))["data"]!["version"]!;
        var r = await f.Cliente(f.Docente, "DOCENTE")
            .PostAsJsonAsync($"{Base}/evaluaciones/{id}/anular", new { version, motivo = "Motivo suficientemente largo" });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    // ── Permisos ─────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task Impide_acceso_a_alumnos_no_autorizados()
    {
        var docente = f.Cliente(f.Docente, "DOCENTE");
        var id = await InicialFinalizadaLectura(docente, f.Alumno);

        // Docente de otro grupo cambiando el id en la URL.
        var otro = f.Cliente(f.DocenteOtro, "DOCENTE");
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetAsync($"{Base}/alumnos/{f.Alumno}/evaluaciones")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetAsync($"{Base}/evaluaciones/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetAsync($"{Base}/alumnos/{f.Alumno}/resumen")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetAsync($"{Base}/alumnos/{f.Alumno}/pares")).StatusCode);

        // Alumno inexistente: misma respuesta (no revela existencia).
        Assert.Equal(HttpStatusCode.Forbidden, (await docente.GetAsync($"{Base}/alumnos/{Guid.NewGuid()}/evaluaciones")).StatusCode);

        // USEBEQ de otra escuela no ve; el de la escuela sí, sin registrar.
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Cliente(f.UsebeqOtra, "ADMIN").GetAsync($"{Base}/evaluaciones/{id}")).StatusCode);
        var usebeq = f.Cliente(f.Usebeq, "ADMIN");
        Assert.Equal(HttpStatusCode.OK, (await usebeq.GetAsync($"{Base}/evaluaciones/{id}")).StatusCode);
        var ctx = (await Json(await usebeq.GetAsync($"{Base}/alumnos/{f.Alumno}/contexto")))["data"]!;
        Assert.False((bool)ctx["permisos"]!["puedeRegistrar"]!);
        Assert.Null(ctx["alumno"]!["curp"]); // el encabezado no expone CURP
        var (lec, _, _) = await Estructura();
        Assert.Equal(HttpStatusCode.Forbidden, (await usebeq.PostAsJsonAsync($"{Base}/evaluaciones", new
        {
            alumnoId = f.Alumno, instrumentoId = f.InstrumentoDemoId, tipo = "INICIAL", fechaAplicacion = Hoy, areaIds = new[] { lec }
        })).StatusCode);

        // Padres/tutores: sin acceso por defecto.
        var tutor = f.Cliente(f.Tutor, "TUTOR");
        Assert.Equal(HttpStatusCode.Forbidden, (await tutor.GetAsync($"{Base}/alumnos/{f.Alumno}/evaluaciones")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tutor.GetAsync($"{Base}/instrumentos")).StatusCode);

        // Sin token.
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.App.CreateClient().GetAsync($"{Base}/instrumentos")).StatusCode);
    }

    [PostgresFact]
    public async Task Solo_el_responsable_edita_su_borrador()
    {
        var docente = f.Cliente(f.Docente, "DOCENTE");
        var (id, v) = await CrearInicial(docente, f.Alumno, []);
        var (lec, _, _) = await Estructura();
        var esp = f.Cliente(f.Especialista, "ESPECIALISTA");
        var r = await esp.PutAsJsonAsync($"{Base}/evaluaciones/{id}", new { version = v, fechaAplicacion = Hoy, areaIds = new[] { lec } });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [PostgresFact]
    public async Task Historial_paginado_y_filtrado()
    {
        var c = f.Cliente(f.Docente, "DOCENTE");
        await CrearInicial(c, f.Alumno, [], fecha: Dias(-60));
        var pag = (await Json(await c.GetAsync($"{Base}/alumnos/{f.Alumno}/evaluaciones?tamanoPagina=1&pagina=1&estado=BORRADOR")))["data"]!;
        Assert.Single(pag["items"]!.AsArray());
        Assert.True((int)pag["total"]! >= 1);
        Assert.All(pag["items"]!.AsArray(), e => Assert.Equal("BORRADOR", (string)e!["estado"]!));

        var rango = (await Json(await c.GetAsync($"{Base}/alumnos/{f.Alumno}/evaluaciones?desde={Dias(-61)}&hasta={Dias(-59)}")))["data"]!;
        Assert.All(rango["items"]!.AsArray(), e => Assert.Equal(Dias(-60), (string)e!["fechaAplicacion"]!));

        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"{Base}/alumnos/{f.Alumno}/evaluaciones?estado=OTRO")).StatusCode);
    }

    // ── Administración de instrumentos ───────────────────────────────────────

    [PostgresFact]
    public async Task Usebeq_da_de_alta_y_valida_instrumentos_y_los_demas_no()
    {
        var req = Unit.InstrumentoReglasTests.Valido();
        req.Clave = $"INT-{Guid.NewGuid():N}"[..20];

        Assert.Equal(HttpStatusCode.Forbidden,
            (await f.Cliente(f.Docente, "DOCENTE").PostAsJsonAsync($"{Base}/instrumentos", req)).StatusCode);

        var usebeq = f.Cliente(f.Usebeq, "ADMIN");
        var alta = await usebeq.PostAsJsonAsync($"{Base}/instrumentos", req);
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
        var id = (int)(await Json(alta))["data"]!["id"]!;

        // Misma clave y versión: conflicto (se publica una versión nueva).
        Assert.Equal(HttpStatusCode.Conflict, (await usebeq.PostAsJsonAsync($"{Base}/instrumentos", req)).StatusCode);

        // Estructura inválida: errores por campo.
        req.Version = "2.0";
        req.Escalas[0].Tipo = "NOMINAL";
        var invalido = await usebeq.PostAsJsonAsync($"{Base}/instrumentos", req);
        Assert.Equal(HttpStatusCode.BadRequest, invalido.StatusCode);
        Assert.NotNull((await Json(invalido))["errores"]!["escalas[0].direccion"]);

        var instr = (await Json(await usebeq.GetAsync($"{Base}/instrumentos/{id}")))["data"]!;
        Assert.Equal("PENDIENTE", (string)instr["estadoValidacion"]!);

        // Validar exige referencia; con ella queda VALIDADO con fecha.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await usebeq.PutAsJsonAsync($"{Base}/instrumentos/{id}/estado", new { estadoValidacion = "VALIDADO", disponible = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await usebeq.PutAsJsonAsync($"{Base}/instrumentos/{id}/estado", new { estadoValidacion = "VALIDADO", notaValidacion = "Oficio USEBEQ/123/2026", disponible = true })).StatusCode);
        var lista = (await Json(await usebeq.GetAsync($"{Base}/instrumentos?soloDisponibles=false")))["data"]!.AsArray();
        var item = lista.Single(x => (int)x!["id"]! == id)!;
        Assert.Equal("VALIDADO", (string)item["estadoValidacion"]!);
        Assert.NotNull(item["validadoEn"]);

        // Retirado: deja de ofrecerse para nuevas evaluaciones.
        await usebeq.PutAsJsonAsync($"{Base}/instrumentos/{id}/estado", new { estadoValidacion = "RETIRADO", notaValidacion = "Sustituido", disponible = true });
        var disponibles = (await Json(await f.Cliente(f.Docente, "DOCENTE").GetAsync($"{Base}/instrumentos")))["data"]!.AsArray();
        Assert.DoesNotContain(disponibles, x => (int)x!["id"]! == id);

        // El de demostración no puede marcarse como validado.
        Assert.Equal(HttpStatusCode.BadRequest, (await usebeq.PutAsJsonAsync($"{Base}/instrumentos/{f.InstrumentoDemoId}/estado",
            new { estadoValidacion = "VALIDADO", notaValidacion = "x", disponible = true })).StatusCode);

        var historial = (await Json(await usebeq.GetAsync($"{Base}/instrumentos/{id}/historial")))["data"]!.AsArray();
        Assert.Equal(3, historial.Count);
    }
}
