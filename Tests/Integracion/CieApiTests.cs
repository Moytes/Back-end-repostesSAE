using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Dapper;
using Npgsql;

namespace Back_end_RepostesSAE.Tests.Integracion;

[Collection("PostgresIntegration")]
public class CieApiTests(BaseDatosFixture fixture) : IClassFixture<BaseDatosFixture>
{
    [PostgresFact]
    public async Task Captura_atomica_reintento_comparacion_y_permisos()
    {
        await using var db = new NpgsqlConnection(fixture.Conexion);
        await db.ExecuteAsync("""
            CREATE TABLE cie_dimensiones(id int PRIMARY KEY,clave text,nombre text,color_hex text,descripcion text,orden int);
            CREATE TABLE cie_indicadores(id int PRIMARY KEY,dimension_id int,codigo text,nombre text,descripcion text,orden int);
            CREATE TABLE cie_subindicadores(id int PRIMARY KEY,indicador_id int,codigo text,nombre text,descripcion text,orden int);
            CREATE TABLE cie_evaluaciones(id serial PRIMARY KEY,alumno_id uuid,evaluador_id uuid,ciclo_id int,dimension_id int,
                observaciones text,momento text,evaluacion_base_id int,client_request_id uuid,
                fecha date DEFAULT current_date,estado text DEFAULT 'EN_PROCESO',created_at timestamptz DEFAULT now(),updated_at timestamptz DEFAULT now(),
                UNIQUE(evaluador_id,client_request_id));
            CREATE TABLE cie_respuestas(evaluacion_id int,subindicador_id int,logrado bool,nivel_ayuda smallint,respuesta_tipo text,observacion text,
                UNIQUE(evaluacion_id,subindicador_id));
            INSERT INTO cie_dimensiones VALUES (1,'DEMO','Dimensión de prueba',NULL,NULL,1);
            INSERT INTO cie_indicadores VALUES (1,1,'D1','Indicador de prueba',NULL,1);
            INSERT INTO cie_subindicadores VALUES (11,1,'D1A','Subindicador de prueba',NULL,1),(12,1,'D1B','Subindicador sin dato',NULL,2);
            """);
        var client = fixture.Cliente(fixture.Especialista, "ESPECIALISTA");
        const string url = "/api/clinical/cie/evaluaciones";
        var requestId = Guid.NewGuid();
        var initial = new {
            alumnoId = fixture.Alumno, cicloId = 1, dimensionId = 1, momento = "INICIAL", clientRequestId = requestId,
            respuestas = new[] { new { subindicadorId = 11, logrado = false, nivelAyuda = 3 } }
        };
        var created = await client.PostAsJsonAsync(url, initial);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (int)(await created.Content.ReadFromJsonAsync<JsonNode>())!["data"]!;
        var retry = await client.PostAsJsonAsync(url, initial);
        Assert.Equal(id, (int)(await retry.Content.ReadFromJsonAsync<JsonNode>())!["data"]!);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT count(*) FROM cie_respuestas"));
        var changedRetry = await client.PostAsJsonAsync(url, new {
            alumnoId = fixture.Alumno, cicloId = 1, dimensionId = 1, momento = "INICIAL", clientRequestId = requestId,
            respuestas = new[] { new { subindicadorId = 11, logrado = true, nivelAyuda = 3 } }
        });
        Assert.Equal(HttpStatusCode.Conflict, changedRetry.StatusCode);

        var invalid = await client.PostAsJsonAsync(url, new {
            alumnoId = fixture.Alumno, cicloId = 1, dimensionId = 1, momento = "INICIAL",
            respuestas = new[] { new { subindicadorId = 999, logrado = true } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT count(*) FROM cie_evaluaciones"));

        var invalidYear = await client.PostAsJsonAsync(url, new {
            alumnoId = fixture.Alumno, cicloId = 999, dimensionId = 1, momento = "INICIAL"
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidYear.StatusCode);

        var after = await client.PostAsJsonAsync(url, new {
            alumnoId = fixture.Alumno, cicloId = 1, dimensionId = 1, momento = "SEGUIMIENTO", evaluacionBaseId = id,
            clientRequestId = Guid.NewGuid(),
            respuestas = new[] { new { subindicadorId = 11, logrado = true, nivelAyuda = 1 } }
        });
        Assert.Equal(HttpStatusCode.Created, after.StatusCode);
        var afterId = (int)(await after.Content.ReadFromJsonAsync<JsonNode>())!["data"]!;
        var comparison = await client.GetFromJsonAsync<JsonNode>($"{url}/comparar?despuesId={afterId}");
        Assert.Equal(1, (int)comparison!["data"]!["resumen"]!["mejoraron"]!);
        Assert.Equal(1, (int)comparison["data"]!["resumen"]!["sinDato"]!);
        Assert.Null(comparison["data"]!["resumen"]!["diferenciaPuntos"]);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{url}/comparar?despuesId={id}&antesId={afterId}")).StatusCode);

        var otherStudent = await client.PostAsJsonAsync(url, new {
            alumnoId = fixture.AlumnoOtroGrupo, cicloId = 1, dimensionId = 1, momento = "INICIAL",
            respuestas = new[] { new { subindicadorId = 11, logrado = true } }
        });
        var otherId = (int)(await otherStudent.Content.ReadFromJsonAsync<JsonNode>())!["data"]!;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{url}/comparar?despuesId={afterId}&antesId={otherId}")).StatusCode);
        var outsider = fixture.Cliente(fixture.UsebeqOtra, "ESPECIALISTA");
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync($"{url}/comparar?despuesId={afterId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fixture.Cliente(fixture.Docente, "DOCENTE").PostAsJsonAsync(url, initial)).StatusCode);
    }
}
