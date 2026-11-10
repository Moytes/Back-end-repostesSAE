using Back_end_RepostesSAE.Controllers;
using Back_end_RepostesSAE.Models.Dto;
using Back_end_RepostesSAE.Repositories;

namespace Back_end_RepostesSAE.Services;

/// <summary>
/// Arma el resumen de avance de un alumno (última comparación válida y evolución por área
/// por instrumento, más el cumplimiento de actividades en bloque aparte). Lo usan la API y
/// el PDF del expediente. No verifica permisos: eso es responsabilidad del llamador.
/// </summary>
public static class ResumenAvanceBuilder
{
    /// <summary>Máximo de comparaciones recalculadas por instrumento.</summary>
    private const int MaxPares = 20;

    public static async Task<ResumenAvanceDto> Construir(IEvaluacionPedagogicaRepository repo, AlumnoContextoDto alumno)
    {
        var (finalizadas, borradores) = await repo.GetConteos(alumno.Id);
        var resumen = new ResumenAvanceDto
        {
            Alumno = alumno,
            EvaluacionesFinalizadas = finalizadas,
            Borradores = borradores,
            CumplimientoActividades = await repo.GetCumplimiento(alumno.Id)
        };

        var pares = await repo.GetPares(alumno.Id);
        foreach (var grupo in pares.GroupBy(p => p.InstrumentoId))
        {
            var instrumento = await repo.GetInstrumento(grupo.Key);
            if (instrumento == null) continue;

            var item = new ResumenInstrumentoDto { Instrumento = EvaluacionesPedagogicasController.Resumir(instrumento) };
            var evolucion = new Dictionary<int, EvolucionAreaDto>();

            var cronologico = grupo.OrderBy(p => p.PosteriorFecha).ThenBy(p => p.PosteriorId).TakeLast(MaxPares).ToList();
            foreach (var par in cronologico)
            {
                var a = await repo.GetParaComparar(par.InicialId);
                var b = await repo.GetParaComparar(par.PosteriorId);
                if (a == null || b == null) continue;
                var (cobertura, areas) = AvanceComparador.Comparar(instrumento, a, b);

                foreach (var area in areas.Where(x => x.EvaluadaEnInicial && x.EvaluadaEnPosterior))
                {
                    if (!evolucion.TryGetValue(area.AreaId, out var ev))
                        evolucion[area.AreaId] = ev = new EvolucionAreaDto { AreaId = area.AreaId, Nombre = area.Nombre };
                    ev.Puntos.Add(new PuntoEvolucionDto
                    {
                        InicialId = par.InicialId,
                        PosteriorId = par.PosteriorId,
                        PosteriorFecha = par.PosteriorFecha,
                        Cobertura = area.Cobertura
                    });
                }

                if (par == cronologico[^1])
                {
                    item.UltimaComparacion = par;
                    item.Cobertura = cobertura;
                    item.IndicadoresPendientes = areas
                        .SelectMany(ar => ar.Indicadores
                            .Where(i => i.Cambio == CambioIndicador.InformacionInsuficiente)
                            .Select(i => new IndicadorPendienteDto
                            {
                                IndicadorId = i.IndicadorId,
                                Clave = i.Clave,
                                Descripcion = i.Descripcion,
                                AreaNombre = ar.Nombre,
                                Motivo = i.Motivo ?? "Información insuficiente."
                            }))
                        .ToList();
                }
            }

            item.EvolucionPorArea = evolucion.Values.OrderBy(e => e.Nombre).ToList();
            resumen.PorInstrumento.Add(item);
        }

        resumen.PorInstrumento = resumen.PorInstrumento
            .OrderByDescending(i => i.UltimaComparacion?.PosteriorFecha).ToList();
        return resumen;
    }
}
