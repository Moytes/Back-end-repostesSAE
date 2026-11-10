using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Back_end_RepostesSAE.Migrations;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace Back_end_RepostesSAE.Tests.Integracion;

/// <summary>
/// Solo corre si existe la variable PED_TEST_PG (cadena de conexión a un PostgreSQL de
/// pruebas con permiso para crear bases). Nunca usar contra la base real.
/// </summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PED_TEST_PG")))
            Skip = "Defina PED_TEST_PG para ejecutar las pruebas de integración.";
    }
}

/// <summary>
/// Crea una base temporal con el esquema compartido mínimo, aplica la migración real del
/// módulo y el instrumento de demostración, y levanta la API en memoria.
/// </summary>
public sealed class BaseDatosFixture : IAsyncLifetime
{
    private const string Secreto = "clave-de-pruebas-solo-para-integracion-0123456789";
    private readonly string? _admin = Environment.GetEnvironmentVariable("PED_TEST_PG");
    private string _db = string.Empty;

    public string Conexion { get; private set; } = string.Empty;
    public WebApplicationFactory<Program> App { get; private set; } = null!;

    // Escenario: escuela 1 (con dos grupos) y escuela 2.
    public readonly Guid Docente = Guid.NewGuid();        // grupo 11 de la escuela 1
    public readonly Guid DocenteOtro = Guid.NewGuid();    // grupo 12 de la escuela 1
    public readonly Guid Especialista = Guid.NewGuid();   // escuela 1
    public readonly Guid Usebeq = Guid.NewGuid();         // consulta institucional, escuela 1
    public readonly Guid UsebeqOtra = Guid.NewGuid();     // consulta institucional, escuela 2
    public readonly Guid Tutor = Guid.NewGuid();
    public readonly Guid Alumno = Guid.NewGuid();         // grupo 11, con área de apoyo
    public readonly Guid AlumnoOtroGrupo = Guid.NewGuid();// grupo 12
    public int InstrumentoDemoId { get; private set; }

    public async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(_admin)) return;

        _db = $"ped_test_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(_admin))
            await admin.ExecuteAsync($"CREATE DATABASE {_db};");

        Conexion = new NpgsqlConnectionStringBuilder(_admin) { Database = _db }.ConnectionString;
        var dir = Path.Combine(AppContext.BaseDirectory, "Integracion");

        await using (var conn = new NpgsqlConnection(Conexion))
        {
            await conn.ExecuteAsync(await File.ReadAllTextAsync(Path.Combine(dir, "esquema-compartido-minimo.sql")));
            await conn.ExecuteAsync(AddEvaluacionesPedagogicas.UpSql);
            await conn.ExecuteAsync(await File.ReadAllTextAsync(Path.Combine(dir, "demo-instrumento-avance.sql")));
            InstrumentoDemoId = await conn.ExecuteScalarAsync<int>("SELECT id FROM ped_instrumentos WHERE clave = 'DEMO-AVANCE';");
            await conn.ExecuteAsync("""
                INSERT INTO school VALUES (1, 'Escuela Uno', NULL), (2, 'Escuela Dos', NULL);
                INSERT INTO grade VALUES (1, 2);
                INSERT INTO "group" VALUES (11, 'A', 1, 1), (12, 'B', 1, 1);
                INSERT INTO "user" (id, name, father_last_name) VALUES
                    (@Docente, 'Docente', 'Uno'), (@DocenteOtro, 'Docente', 'Dos'), (@Especialista, 'Especialista', 'Uno'),
                    (@Usebeq, 'Usebeq', 'Uno'), (@UsebeqOtra, 'Usebeq', 'Dos'), (@Tutor, 'Tutor', 'Uno');
                INSERT INTO user_group VALUES (@Docente, 11), (@DocenteOtro, 12);
                INSERT INTO user_school VALUES (@Especialista, 1), (@Usebeq, 1), (@UsebeqOtra, 2);
                INSERT INTO student (id, name, father_last_name, curp, school_id) VALUES
                    (@Alumno, 'Ana', 'Prueba', 'CURPSECRETA', 1), (@AlumnoOtroGrupo, 'Beto', 'Prueba', NULL, 1);
                INSERT INTO registration (student_id, group_id, school_year_id) VALUES (@Alumno, 11, 1), (@AlumnoOtroGrupo, 12, 1);
                INSERT INTO student_attention_area VALUES (@Alumno, 1), (@AlumnoOtroGrupo, 1);
                INSERT INTO materiales VALUES (1, 'Memorama de letras'), (2, 'Conteo con fichas');
                INSERT INTO asignaciones (id, material_id) VALUES (501, 1), (502, 2), (503, 2);
                INSERT INTO asignacion_alumnos (asignacion_id, alumno_id, estado) VALUES
                    (501, @Alumno, 'COMPLETADO'), (502, @Alumno, 'PENDIENTE'), (503, @AlumnoOtroGrupo, 'COMPLETADO');
                """, new { Docente, DocenteOtro, Especialista, Usebeq, UsebeqOtra, Tutor, Alumno, AlumnoOtroGrupo });
        }

        // Variables de entorno (y entorno "Testing") para no cargar user-secrets ni appsettings reales.
        Environment.SetEnvironmentVariable("ConnectionStrings__ReportsDb", Conexion);
        Environment.SetEnvironmentVariable("Jwt__Issuer", "pruebas");
        Environment.SetEnvironmentVariable("Jwt__Audience", "pruebas");
        Environment.SetEnvironmentVariable("Jwt__SecretKey", Secreto);
        Environment.SetEnvironmentVariable("EvaluacionesPedagogicas__Perfiles__DOCENTE__Alcance", "GRUPO");
        Environment.SetEnvironmentVariable("EvaluacionesPedagogicas__Perfiles__DOCENTE__Registrar", "true");
        Environment.SetEnvironmentVariable("EvaluacionesPedagogicas__Perfiles__ESPECIALISTA__Alcance", "ESCUELA_AREA");
        Environment.SetEnvironmentVariable("EvaluacionesPedagogicas__Perfiles__ESPECIALISTA__Registrar", "true");
        Environment.SetEnvironmentVariable("EvaluacionesPedagogicas__Perfiles__ESPECIALISTA__AnularFinalizadas", "true");
        Environment.SetEnvironmentVariable("EvaluacionesPedagogicas__Perfiles__ADMIN__Alcance", "ESCUELA");
        Environment.SetEnvironmentVariable("EvaluacionesPedagogicas__Perfiles__ADMIN__Registrar", "false");

        App = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Testing"));
    }

    public HttpClient Cliente(Guid usuario, string rol)
    {
        var token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "pruebas",
            audience: "pruebas",
            claims: [new Claim(ClaimTypes.NameIdentifier, usuario.ToString()), new Claim(ClaimTypes.Role, rol)],
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secreto)), SecurityAlgorithms.HmacSha256)));
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public async Task DisposeAsync()
    {
        if (string.IsNullOrWhiteSpace(_admin)) return;
        await App.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(_admin);
        await admin.ExecuteAsync($"DROP DATABASE IF EXISTS {_db} WITH (FORCE);");
    }
}
