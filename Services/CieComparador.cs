using Back_end_RepostesSAE.Models.Dto;

namespace Back_end_RepostesSAE.Services;

/// <summary>
/// Compara dos evaluaciones CIE de la misma dimensión (antes/después). No toca la base de
/// datos: recibe el catálogo de la dimensión y las respuestas de ambas evaluaciones.
/// </summary>
public static class CieComparador
{
    public static CieComparacionDto Comparar(
        CieEvaluacionInfoDto antes,
        CieEvaluacionInfoDto despues,
        IReadOnlyList<CieIndicadorDto> indicadores,
        IReadOnlyList<CieRespuestaComparableDto> respuestas)
    {
        var respAntes = respuestas.Where(r => r.EvaluacionId == antes.Id)
            .ToDictionary(r => r.SubindicadorId);
        var respDespues = respuestas.Where(r => r.EvaluacionId == despues.Id)
            .ToDictionary(r => r.SubindicadorId);

        var resultado = new CieComparacionDto
        {
            AlumnoId = despues.AlumnoId,
            AlumnoNombre = despues.AlumnoNombre,
            DimensionId = despues.DimensionId,
            DimensionNombre = despues.DimensionNombre ?? antes.DimensionNombre,
            Antes = antes,
            Despues = despues
        };

        var resumen = resultado.Resumen;

        foreach (var indicador in indicadores)
        {
            var item = new CieComparacionIndicadorDto
            {
                IndicadorId = indicador.Id,
                Codigo = indicador.Codigo,
                Nombre = indicador.Nombre,
                TotalSubindicadores = indicador.Subindicadores.Count
            };

            foreach (var sub in indicador.Subindicadores)
            {
                var a = respAntes.GetValueOrDefault(sub.Id);
                var d = respDespues.GetValueOrDefault(sub.Id);

                var fila = new CieComparacionSubindicadorDto
                {
                    SubindicadorId = sub.Id,
                    Codigo = sub.Codigo,
                    Nombre = sub.Nombre,
                    LogradoAntes = a?.Logrado,
                    LogradoDespues = d?.Logrado,
                    NivelAyudaAntes = a?.NivelAyuda,
                    NivelAyudaDespues = d?.NivelAyuda,
                    Cambio = ClasificarCambio(a, d)
                };
                item.Subindicadores.Add(fila);

                if (fila.LogradoAntes == true) item.LogradosAntes++;
                if (fila.LogradoDespues == true) item.LogradosDespues++;

                switch (fila.Cambio)
                {
                    case CieCambio.Mejoro: resumen.Mejoraron++; break;
                    case CieCambio.Empeoro: resumen.Empeoraron++; break;
                    case CieCambio.SinCambio: resumen.SinCambio++; break;
                    default: resumen.SinDato++; break;
                }
            }

            resultado.Indicadores.Add(item);

            resumen.TotalSubindicadores += item.TotalSubindicadores;
            resumen.LogradosAntes += item.LogradosAntes;
            resumen.LogradosDespues += item.LogradosDespues;
        }

        return resultado;
    }

    /// <summary>
    /// Primero manda el logro (no logrado → logrado es mejora). Si el logro no cambió, decide el
    /// nivel de ayuda: necesitar menos ayuda (número menor) es mejora.
    /// </summary>
    public static string ClasificarCambio(CieRespuestaComparableDto? antes, CieRespuestaComparableDto? despues)
    {
        var logradoAntes = antes?.Logrado;
        var logradoDespues = despues?.Logrado;
        var ayudaAntes = antes?.NivelAyuda;
        var ayudaDespues = despues?.NivelAyuda;

        if (logradoAntes is { } la && logradoDespues is { } ld && la != ld)
            return ld ? CieCambio.Mejoro : CieCambio.Empeoro;

        if (ayudaAntes is { } aa && ayudaDespues is { } ad && aa != ad)
            return ad < aa ? CieCambio.Mejoro : CieCambio.Empeoro;

        var hayComparacion = (logradoAntes.HasValue && logradoDespues.HasValue)
                             || (ayudaAntes.HasValue && ayudaDespues.HasValue);
        return hayComparacion ? CieCambio.SinCambio : CieCambio.SinDato;
    }

}
