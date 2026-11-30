using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Dapper;
using Npgsql;

namespace Back_end_RepostesSAE.Tests.Integracion;

[Collection("PostgresIntegration")]
public sealed class EvaluacionesPsicopedagogicasApiTests(BaseDatosFixture fixture) : IClassFixture<BaseDatosFixture>
{
    [PostgresFact]
    public async Task Crea_consulta_actualiza_sincroniza_bap_y_colaboradores_con_control_de_alcance()
    {
        await using var db = new NpgsqlConnection(fixture.Conexion);
        await db.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS school_year (id int PRIMARY KEY, name text NOT NULL);
            INSERT INTO school_year VALUES (1, '2026-2027') ON CONFLICT (id) DO NOTHING;
            CREATE TABLE IF NOT EXISTS evaluaciones_psicopedagogicas (
                id serial PRIMARY KEY,
                alumno_id uuid NOT NULL,
                ciclo_id int NOT NULL,
                fecha_elaboracion date NOT NULL DEFAULT current_date,
                areas_evaluar text[] NOT NULL DEFAULT ARRAY[]::text[],
                instrumentos_aplicar text[] NOT NULL DEFAULT ARRAY[]::text[],
                instrumentos_detalle text,
                motivo_evaluacion text,
                conducta_evaluacion text,
                antecedentes_embarazo text,
                antecedentes_heredo text,
                desarrollo_motor text,
                desarrollo_lenguaje text,
                historia_medica text,
                historia_escolar text,
                situacion_familiar text,
                descripcion_alumno text,
                contexto_familiar text,
                contexto_escolar text,
                contexto_social text,
                desarrollo_fisico text,
                desarrollo_cognitivo text,
                desarrollo_socioafectivo text,
                evaluacion_aprendizajes text,
                creatividad text,
                interpretacion_resultados text,
                conclusiones text,
                estado varchar(20) DEFAULT 'BORRADOR' CHECK (estado IN ('BORRADOR','EN_REVISION','FIRMADA','ENTREGADA')),
                created_at timestamptz DEFAULT now(),
                updated_at timestamptz DEFAULT now()
            );
            CREATE TABLE IF NOT EXISTS eval_psico_bap (
                id serial PRIMARY KEY,
                eval_psico_id int NOT NULL REFERENCES evaluaciones_psicopedagogicas(id) ON DELETE CASCADE,
                tipo_bap varchar(100),
                contexto varchar(100),
                indicador_inclusion text,
                descripcion text
            );
            CREATE TABLE IF NOT EXISTS eval_psico_colaboradores (
                id serial PRIMARY KEY,
                eval_psico_id int NOT NULL REFERENCES evaluaciones_psicopedagogicas(id) ON DELETE CASCADE,
                usuario_id uuid,
                nombre_externo varchar(200),
                rol_colaborador varchar(100),
                firma_digital boolean DEFAULT false,
                fecha_firma timestamptz
            );
            """);

        const string url = "/api/clinical/evaluaciones-psicopedagogicas";
        var esp = fixture.Cliente(fixture.Especialista, "ESPECIALISTA");

        // Rechaza campos obligatorios incompletos o estado no editable.
        var invalida = await esp.PostAsJsonAsync(url, new
        {
            alumnoId = fixture.Alumno,
            cicloId = 1,
            motivoEvaluacion = "",
            areasEvaluar = Array.Empty<string>(),
            instrumentosAplicar = Array.Empty<string>()
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalida.StatusCode);

        var estadoInvalido = await esp.PostAsJsonAsync(url, new
        {
            alumnoId = fixture.Alumno,
            cicloId = 1,
            motivoEvaluacion = "Valoración",
            areasEvaluar = new[] { "Cognitiva" },
            instrumentosAplicar = new[] { "WISC-V" },
            estado = "FIRMADA"
        });
        Assert.Equal(HttpStatusCode.BadRequest, estadoInvalido.StatusCode);

        // Crea borrador válido.
        var creada = await esp.PostAsJsonAsync(url, new
        {
            alumnoId = fixture.Alumno,
            cicloId = 1,
            motivoEvaluacion = "Seguimiento de lectura",
            areasEvaluar = new[] { "Cognitiva", "Lenguaje" },
            instrumentosAplicar = new[] { "WISC-V", "PROLEC-R" },
            instrumentosDetalle = "Aplicación parcial",
            estado = "BORRADOR"
        });
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);
        var id = (int)(await creada.Content.ReadFromJsonAsync<JsonNode>())!["data"]!;

        // Listado y detalle.
        var lista = await esp.GetFromJsonAsync<JsonNode>($"{url}?studentId={fixture.Alumno}");
        Assert.Contains(lista!["data"]!.AsArray(), item => (int)item!["id"]! == id);

        var detalle = await esp.GetFromJsonAsync<JsonNode>($"{url}/{id}");
        Assert.Equal("BORRADOR", (string)detalle!["data"]!["estado"]!);
        Assert.Equal("Seguimiento de lectura", (string)detalle["data"]!["motivoEvaluacion"]!);

        // Actualiza a EN_REVISION y sincroniza BAP y colaboradores.
        var act = await esp.PutAsJsonAsync($"{url}/{id}", new
        {
            alumnoId = fixture.Alumno,
            cicloId = 1,
            motivoEvaluacion = "Seguimiento de lectura",
            areasEvaluar = new[] { "Cognitiva" },
            instrumentosAplicar = new[] { "WISC-V" },
            conclusiones = "Conclusión preliminar",
            estado = "EN_REVISION"
        });
        Assert.Equal(HttpStatusCode.OK, act.StatusCode);

        var bapRes = await esp.PutAsJsonAsync($"{url}/{id}/bap", new
        {
            items = new[] { new { tipoBap = "Pedagógica", contexto = "Aula", indicadorInclusion = "Adecuación", descripcion = "Lectura guiada" } }
        });
        Assert.Equal(HttpStatusCode.OK, bapRes.StatusCode);
        var baps = await esp.GetFromJsonAsync<JsonNode>($"{url}/{id}/bap");
        Assert.Single(baps!["data"]!.AsArray());

        var colRes = await esp.PutAsJsonAsync($"{url}/{id}/colaboradores", new
        {
            items = new[] { new { nombreExterno = "Mtra. Laura", rolColaborador = "Docente titular" } }
        });
        Assert.Equal(HttpStatusCode.OK, colRes.StatusCode);
        var cols = await esp.GetFromJsonAsync<JsonNode>($"{url}/{id}/colaboradores");
        Assert.Single(cols!["data"]!.AsArray());

        // Control de acceso: docente y especialista de otra escuela son rechazados.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fixture.Cliente(fixture.Docente, "DOCENTE").GetAsync($"{url}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fixture.Cliente(fixture.UsebeqOtra, "ESPECIALISTA").GetAsync($"{url}/{id}")).StatusCode);
    }
}
