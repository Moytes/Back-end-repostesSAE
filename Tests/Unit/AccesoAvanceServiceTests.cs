using System.Security.Claims;
using Back_end_RepostesSAE.Repositories;
using Back_end_RepostesSAE.Services;
using Microsoft.Extensions.Configuration;

namespace Back_end_RepostesSAE.Tests.Unit;

public class AccesoAvanceServiceTests
{
    private sealed class ScopeRepositoryFake(
        bool enGrupo = false,
        bool enEscuelaArea = false,
        bool enEscuela = false) : IScopeRepository
    {
        public Task<int[]> GetAllowedSchoolIds(Guid userId) => Task.FromResult(new[] { 1 });
        public Task<bool> IsStudentInScope(Guid studentId, int[] allowedSchoolIds, int[] attentionAreaIds) => Task.FromResult(enEscuelaArea);
        public Task<bool> IsStudentInDocenteGroup(Guid userId, Guid studentId) => Task.FromResult(enGrupo);
        public Task<IEnumerable<Guid>> GetDocenteStudentIds(Guid userId) => Task.FromResult<IEnumerable<Guid>>([]);
        public Task<bool> IsStudentInSchools(Guid studentId, int[] allowedSchoolIds) => Task.FromResult(enEscuela);
    }

    private static ClaimsPrincipal Usuario(string rol, Guid? id = null) => new(new ClaimsIdentity([
        new Claim(ClaimTypes.NameIdentifier, (id ?? Guid.NewGuid()).ToString()),
        new Claim(ClaimTypes.Role, rol)
    ], "Test"));

    private static IConfiguration ConfigConAdminInstitucional() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EvaluacionesPedagogicas:Perfiles:DOCENTE:Alcance"] = "GRUPO",
            ["EvaluacionesPedagogicas:Perfiles:DOCENTE:Registrar"] = "true",
            ["EvaluacionesPedagogicas:Perfiles:ESPECIALISTA:Alcance"] = "ESCUELA_AREA",
            ["EvaluacionesPedagogicas:Perfiles:ESPECIALISTA:Registrar"] = "true",
            ["EvaluacionesPedagogicas:Perfiles:ESPECIALISTA:AnularFinalizadas"] = "true",
            ["EvaluacionesPedagogicas:Perfiles:ADMIN:Alcance"] = "ESCUELA",
            ["EvaluacionesPedagogicas:Perfiles:ADMIN:Registrar"] = "false",
            ["EvaluacionesPedagogicas:RolesGestionInstrumentos:0"] = "ADMIN"
        })
        .Build();

    [Fact]
    public async Task Docente_solo_consulta_y_registra_en_su_grupo_sin_anular_finalizadas()
    {
        var servicio = new AccesoAvanceService(new ScopeRepositoryFake(enGrupo: true), ConfigConAdminInstitucional());
        var permisos = await servicio.PermisosSobreAlumno(Usuario("DOCENTE"), Guid.NewGuid());

        Assert.True(permisos.PuedeConsultar);
        Assert.True(permisos.PuedeRegistrar);
        Assert.False(permisos.PuedeAnularFinalizadas);

        var sinAcceso = new AccesoAvanceService(new ScopeRepositoryFake(enGrupo: false), ConfigConAdminInstitucional());
        var denegado = await sinAcceso.PermisosSobreAlumno(Usuario("DOCENTE"), Guid.NewGuid());
        Assert.False(denegado.PuedeConsultar);
        Assert.False(denegado.PuedeRegistrar);
    }

    [Fact]
    public async Task Especialista_en_alcance_puede_consultar_registrar_y_anular()
    {
        var servicio = new AccesoAvanceService(new ScopeRepositoryFake(enEscuelaArea: true), ConfigConAdminInstitucional());
        var permisos = await servicio.PermisosSobreAlumno(Usuario("ESPECIALISTA"), Guid.NewGuid());

        Assert.True(permisos.PuedeConsultar);
        Assert.True(permisos.PuedeRegistrar);
        Assert.True(permisos.PuedeAnularFinalizadas);
    }

    [Fact]
    public async Task Admin_usebeq_solo_tiene_consulta_institucional_y_gestiona_instrumentos()
    {
        var servicio = new AccesoAvanceService(new ScopeRepositoryFake(enEscuela: true), ConfigConAdminInstitucional());
        var user = Usuario("ADMIN");
        var permisos = await servicio.PermisosSobreAlumno(user, Guid.NewGuid());

        Assert.True(permisos.PuedeConsultar);
        Assert.False(permisos.PuedeRegistrar);
        Assert.False(permisos.PuedeAnularFinalizadas);
        Assert.True(servicio.PuedeGestionarInstrumentos(user));
        Assert.False(servicio.PuedeGestionarInstrumentos(Usuario("DOCENTE")));
    }

    [Fact]
    public async Task Alcance_desconocido_niega_el_acceso_por_seguridad()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["EvaluacionesPedagogicas:Perfiles:AUDITOR:Alcance"] = "GLOBAL",
                ["EvaluacionesPedagogicas:Perfiles:AUDITOR:Registrar"] = "true"
            })
            .Build();
        var servicio = new AccesoAvanceService(new ScopeRepositoryFake(enGrupo: true, enEscuelaArea: true, enEscuela: true), config);
        var permisos = await servicio.PermisosSobreAlumno(Usuario("AUDITOR"), Guid.NewGuid());

        Assert.False(permisos.PuedeConsultar);
        Assert.False(permisos.PuedeRegistrar);
    }
}
