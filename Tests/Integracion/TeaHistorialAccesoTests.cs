using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Dapper;
using Npgsql;

namespace Back_end_RepostesSAE.Tests.Integracion;

[Collection("PostgresIntegration")]
public class TeaHistorialAccesoTests(BaseDatosFixture fixture) : IClassFixture<BaseDatosFixture>
{
    private const string Url = "/api/clinical/history/tea";

    [PostgresFact]
    public async Task Historial_tea_solo_responde_para_alumnos_del_alcance_del_especialista()
    {
        await using var db = new NpgsqlConnection(fixture.Conexion);
        await db.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS tea_screenings (
                id SERIAL PRIMARY KEY, alumno_id UUID NOT NULL, evaluador_id UUID NOT NULL, ciclo_id INT NOT NULL,
                fecha DATE NOT NULL DEFAULT CURRENT_DATE, contexto_obs VARCHAR(50), observaciones_generales TEXT,
                puntaje_total SMALLINT, nivel_alerta VARCHAR(20), requiere_canalizacion BOOLEAN DEFAULT FALSE,
                created_at TIMESTAMPTZ DEFAULT NOW());
            INSERT INTO tea_screenings (alumno_id, evaluador_id, ciclo_id, puntaje_total, nivel_alerta)
            VALUES (@Alumno, @Especialista, 1, 3, 'SIN_ALERTA');
            """, new { fixture.Alumno, fixture.Especialista });

        // Especialista de la escuela del alumno: ve su historial.
        var propio = await fixture.Cliente(fixture.Especialista, "ESPECIALISTA").GetAsync($"{Url}?studentId={fixture.Alumno}");
        Assert.Equal(HttpStatusCode.OK, propio.StatusCode);
        var datos = (await propio.Content.ReadFromJsonAsync<JsonNode>())!["data"]!.AsArray();
        Assert.Single(datos);

        // Cambiar el ID por el de un alumno ajeno (otra escuela / inexistente) no devuelve nada.
        var otraEscuela = fixture.Cliente(fixture.UsebeqOtra, "ESPECIALISTA");
        Assert.Equal(HttpStatusCode.Forbidden, (await otraEscuela.GetAsync($"{Url}?studentId={fixture.Alumno}")).StatusCode);
        var especialista = fixture.Cliente(fixture.Especialista, "ESPECIALISTA");
        Assert.Equal(HttpStatusCode.Forbidden, (await especialista.GetAsync($"{Url}?studentId={Guid.NewGuid()}")).StatusCode);

        // Entrada inválida y perfiles sin permiso clínico.
        Assert.Equal(HttpStatusCode.BadRequest, (await especialista.GetAsync($"{Url}?studentId={Guid.Empty}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fixture.Cliente(fixture.Docente, "DOCENTE").GetAsync($"{Url}?studentId={fixture.Alumno}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.App.CreateClient().GetAsync($"{Url}?studentId={fixture.Alumno}")).StatusCode);
    }
}
