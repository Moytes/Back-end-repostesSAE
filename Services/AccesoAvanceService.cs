using System.Security.Claims;
using Back_end_RepostesSAE.Models.Dto;
using Back_end_RepostesSAE.Repositories;

namespace Back_end_RepostesSAE.Services;

/// <summary>Cómo se determina a qué alumnos alcanza un perfil.</summary>
public static class AlcanceAvance
{
    /// <summary>Alumnos inscritos en los grupos del usuario (docente).</summary>
    public const string Grupo = "GRUPO";

    /// <summary>Escuelas asignadas/zona del usuario y alumnos con área de apoyo (especialista).</summary>
    public const string EscuelaArea = "ESCUELA_AREA";

    /// <summary>Escuelas asignadas/zona del usuario (consulta institucional, p. ej. USEBEQ).</summary>
    public const string Escuela = "ESCUELA";
}

public sealed class PerfilAvanceOptions
{
    public string Alcance { get; set; } = AlcanceAvance.Escuela;
    public bool Registrar { get; set; }
    public bool AnularFinalizadas { get; set; }
}

/// <summary>
/// Configuración "EvaluacionesPedagogicas". Los perfiles se indexan por la clave de rol del
/// JWT (la misma que usan los [Authorize(Roles=...)] del proyecto), no por id numérico.
/// </summary>
public sealed class EvaluacionesPedagogicasOptions
{
    public Dictionary<string, PerfilAvanceOptions> Perfiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string ZonaHoraria { get; set; } = "America/Mexico_City";

    /// <summary>Roles que dan de alta instrumentos y registran su validación (USEBEQ).</summary>
    public string[] RolesGestionInstrumentos { get; set; } = ["ADMIN"];
}

public interface IAccesoAvanceService
{
    Guid? UsuarioId(ClaimsPrincipal user);
    string RolPrincipal(ClaimsPrincipal user);
    bool TieneAlgunPerfil(ClaimsPrincipal user);
    bool PuedeGestionarInstrumentos(ClaimsPrincipal user);
    Task<PermisosAvanceDto> PermisosSobreAlumno(ClaimsPrincipal user, Guid alumnoId);
    DateOnly Hoy();
}

public sealed class AccesoAvanceService(
    IScopeRepository scopeRepository,
    IConfiguration configuration) : IAccesoAvanceService
{
    private readonly EvaluacionesPedagogicasOptions _opciones = Cargar(configuration);

    private int[] AreasApoyo =>
        configuration.GetSection("TodasLasAreaIds").Get<int[]>() ?? [1, 2, 3, 4];

    public static EvaluacionesPedagogicasOptions Cargar(IConfiguration configuration)
    {
        var opciones = new EvaluacionesPedagogicasOptions();
        var seccion = configuration.GetSection("EvaluacionesPedagogicas");
        foreach (var hijo in seccion.GetSection("Perfiles").GetChildren())
        {
            var perfil = new PerfilAvanceOptions();
            hijo.Bind(perfil);
            opciones.Perfiles[hijo.Key] = perfil;
        }
        opciones.ZonaHoraria = seccion["ZonaHoraria"] ?? opciones.ZonaHoraria;
        var roles = seccion.GetSection("RolesGestionInstrumentos").Get<string[]>();
        if (roles is { Length: > 0 }) opciones.RolesGestionInstrumentos = roles;

        // Sin configuración: solo los perfiles que el acta define como registradores. La
        // consulta institucional (USEBEQ) no se supone: debe configurarse explícitamente
        // indicando qué rol la representa (p. ej. EvaluacionesPedagogicas__Perfiles__ADMIN__Alcance=ESCUELA).
        if (opciones.Perfiles.Count == 0)
        {
            opciones.Perfiles["DOCENTE"] = new() { Alcance = AlcanceAvance.Grupo, Registrar = true };
            opciones.Perfiles["ESPECIALISTA"] = new() { Alcance = AlcanceAvance.EscuelaArea, Registrar = true, AnularFinalizadas = true };
        }
        return opciones;
    }

    public Guid? UsuarioId(ClaimsPrincipal user)
    {
        var claim = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(claim, out var id) ? id : null;
    }

    public string RolPrincipal(ClaimsPrincipal user) =>
        Perfiles(user).Select(p => p.Rol).FirstOrDefault()
        ?? user.FindFirst(ClaimTypes.Role)?.Value
        ?? "DESCONOCIDO";

    public bool TieneAlgunPerfil(ClaimsPrincipal user) => Perfiles(user).Any();

    public bool PuedeGestionarInstrumentos(ClaimsPrincipal user) =>
        user.FindAll(ClaimTypes.Role).Any(c => _opciones.RolesGestionInstrumentos.Contains(c.Value, StringComparer.OrdinalIgnoreCase));

    public async Task<PermisosAvanceDto> PermisosSobreAlumno(ClaimsPrincipal user, Guid alumnoId)
    {
        var permisos = new PermisosAvanceDto();
        var userId = UsuarioId(user);
        if (userId == null) return permisos;

        int[]? escuelas = null;
        foreach (var (_, perfil) in Perfiles(user))
        {
            bool enAlcance;
            switch (perfil.Alcance.ToUpperInvariant())
            {
                case AlcanceAvance.Grupo:
                    enAlcance = await scopeRepository.IsStudentInDocenteGroup(userId.Value, alumnoId);
                    break;
                case AlcanceAvance.EscuelaArea:
                    escuelas ??= await scopeRepository.GetAllowedSchoolIds(userId.Value);
                    enAlcance = await scopeRepository.IsStudentInScope(alumnoId, escuelas, AreasApoyo);
                    break;
                case AlcanceAvance.Escuela:
                    escuelas ??= await scopeRepository.GetAllowedSchoolIds(userId.Value);
                    enAlcance = await scopeRepository.IsStudentInSchools(alumnoId, escuelas);
                    break;
                default:
                    enAlcance = false; // Alcance desconocido: se niega en lugar de adivinar.
                    break;
            }

            if (!enAlcance) continue;
            permisos.PuedeConsultar = true;
            permisos.PuedeRegistrar |= perfil.Registrar;
            permisos.PuedeAnularFinalizadas |= perfil.AnularFinalizadas;
        }
        return permisos;
    }

    public DateOnly Hoy()
    {
        TimeZoneInfo zona;
        try { zona = TimeZoneInfo.FindSystemTimeZoneById(_opciones.ZonaHoraria); }
        catch (TimeZoneNotFoundException) { zona = TimeZoneInfo.Utc; }
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zona));
    }

    private IEnumerable<(string Rol, PerfilAvanceOptions Perfil)> Perfiles(ClaimsPrincipal user) =>
        user.FindAll(ClaimTypes.Role)
            .Select(c => c.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(_opciones.Perfiles.ContainsKey)
            .Select(r => (r.ToUpperInvariant(), _opciones.Perfiles[r]));
}
