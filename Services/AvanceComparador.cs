using Back_end_RepostesSAE.Models.Dto;

namespace Back_end_RepostesSAE.Services;

/// <summary>Una evaluación con lo necesario para compararla.</summary>
public sealed record EvaluacionParaComparar(
    EvaluacionCabeceraDto Cabecera,
    IReadOnlyCollection<int> AreaIds,
    IReadOnlyList<RespuestaDto> Respuestas);

/// <summary>
/// Compara una evaluación inicial con una posterior del MISMO instrumento y versión.
///
/// Reglas metodológicas (propuesta de implementación, pendiente de validación USEBEQ):
/// - Solo se comparan indicadores con valor registrado en ambos momentos. "No evaluado" y
///   "sin registro" nunca se interpretan como cero: dan "información insuficiente".
/// - Escalas ordinales y dicotómicas: se comparan posiciones (transición de nivel); no se
///   restan valores porque las distancias entre niveles no son necesariamente iguales.
/// - Solo las escalas de intervalo producen una diferencia numérica.
/// - La dirección de mejora la define el instrumento; si no la define, se informa que hubo
///   un cambio sin calificarlo como avance o disminución.
/// - No calcula porcentajes ni puntajes globales.
/// No toca la base de datos.
/// </summary>
public static class AvanceComparador
{
    public static (CoberturaDto Cobertura, List<ComparacionAreaDto> Areas) Comparar(
        InstrumentoDto instrumento,
        EvaluacionParaComparar inicial,
        EvaluacionParaComparar posterior)
    {
        if (inicial.Cabecera.InstrumentoId != instrumento.Id || posterior.Cabecera.InstrumentoId != instrumento.Id)
            throw new InvalidOperationException("Solo se comparan evaluaciones del mismo instrumento y versión.");

        var escalas = instrumento.Escalas.ToDictionary(e => e.Id);
        var respInicial = inicial.Respuestas.ToDictionary(r => r.IndicadorId);
        var respPosterior = posterior.Respuestas.ToDictionary(r => r.IndicadorId);
        var areasInicial = inicial.AreaIds.ToHashSet();
        var areasPosterior = posterior.AreaIds.ToHashSet();

        var total = new CoberturaDto();
        var areas = new List<ComparacionAreaDto>();

        foreach (var area in instrumento.Areas.OrderBy(a => a.Orden).ThenBy(a => a.Id))
        {
            var enInicial = areasInicial.Contains(area.Id);
            var enPosterior = areasPosterior.Contains(area.Id);
            if (!enInicial && !enPosterior) continue;

            var item = new ComparacionAreaDto
            {
                AreaId = area.Id,
                Nombre = area.Nombre,
                EvaluadaEnInicial = enInicial,
                EvaluadaEnPosterior = enPosterior
            };

            foreach (var ind in area.Indicadores.OrderBy(i => i.Orden).ThenBy(i => i.Id))
            {
                var escala = escalas[ind.EscalaId];
                var fila = CompararIndicador(
                    ind, escala,
                    enInicial ? respInicial.GetValueOrDefault(ind.Id) : null,
                    enPosterior ? respPosterior.GetValueOrDefault(ind.Id) : null);

                if (!enInicial) fila.Motivo = "El área no se evaluó en la evaluación inicial.";
                else if (!enPosterior) fila.Motivo = "El área no se evaluó en la evaluación posterior.";

                item.Indicadores.Add(fila);
                Contar(item.Cobertura, fila);
                Contar(total, fila);
            }

            areas.Add(item);
        }

        return (total, areas);
    }

    public static ComparacionIndicadorDto CompararIndicador(
        IndicadorDto indicador, EscalaDto escala, RespuestaDto? inicial, RespuestaDto? posterior)
    {
        var a = Describir(escala, inicial);
        var b = Describir(escala, posterior);

        var fila = new ComparacionIndicadorDto
        {
            IndicadorId = indicador.Id,
            Clave = indicador.Clave,
            Descripcion = indicador.Descripcion,
            TipoEscala = escala.Tipo,
            Direccion = escala.Direccion,
            Inicial = a,
            Posterior = b
        };

        if (a.Estado != "REGISTRADO" || b.Estado != "REGISTRADO")
        {
            fila.Cambio = CambioIndicador.InformacionInsuficiente;
            fila.Motivo = MotivoInsuficiente(a.Estado, b.Estado);
            return fila;
        }

        if (a.Posicion is null || b.Posicion is null)
        {
            // Valor fuera de la escala: no debería ocurrir (lo impide un trigger), pero no se adivina.
            fila.Cambio = CambioIndicador.InformacionInsuficiente;
            fila.Motivo = "El valor registrado no pertenece a la escala del indicador.";
            return fila;
        }

        int comparacion;
        switch (escala.Tipo)
        {
            case TipoEscala.Nominal:
                fila.Cambio = a.Valor == b.Valor ? CambioIndicador.SinCambio : CambioIndicador.CambioSinDireccion;
                return fila;
            case TipoEscala.Intervalo:
                fila.Diferencia = b.Valor!.Value - a.Valor!.Value;
                comparacion = Math.Sign(b.Valor.Value - a.Valor.Value);
                break;
            default: // ORDINAL, DICOTOMICA: posición en la escala, sin restar valores.
                comparacion = Math.Sign(b.Posicion.Value - a.Posicion.Value);
                break;
        }

        fila.Cambio = Clasificar(comparacion, escala.Direccion);
        return fila;
    }

    /// <summary>comparacion: signo de (posterior − inicial) en la escala.</summary>
    public static string Clasificar(int comparacion, string direccion)
    {
        if (comparacion == 0) return CambioIndicador.SinCambio;
        return direccion switch
        {
            DireccionEscala.MayorEsMejor => comparacion > 0 ? CambioIndicador.Avance : CambioIndicador.Disminucion,
            DireccionEscala.MenorEsMejor => comparacion < 0 ? CambioIndicador.Avance : CambioIndicador.Disminucion,
            _ => CambioIndicador.CambioSinDireccion
        };
    }

    private static ValorComparadoDto Describir(EscalaDto escala, RespuestaDto? r)
    {
        if (r == null) return new ValorComparadoDto { Estado = "SIN_REGISTRO" };
        if (r.NoEvaluado || r.Valor == null)
            return new ValorComparadoDto { Estado = "NO_EVALUADO", Observacion = r.Observacion, Evidencia = r.Evidencia };

        var opcion = escala.Opciones.FirstOrDefault(o => o.Valor == r.Valor);
        return new ValorComparadoDto
        {
            Estado = "REGISTRADO",
            Valor = r.Valor,
            Etiqueta = opcion?.Etiqueta,
            Posicion = opcion?.Orden,
            Observacion = r.Observacion,
            Evidencia = r.Evidencia
        };
    }

    private static string MotivoInsuficiente(string inicial, string posterior)
    {
        static string Texto(string estado) => estado == "NO_EVALUADO" ? "no evaluado" : "sin registro";
        if (inicial != "REGISTRADO" && posterior != "REGISTRADO")
            return $"Inicial: {Texto(inicial)}; posterior: {Texto(posterior)}.";
        return inicial != "REGISTRADO"
            ? $"En la evaluación inicial está {Texto(inicial)}."
            : $"En la evaluación posterior está {Texto(posterior)}.";
    }

    private static void Contar(CoberturaDto c, ComparacionIndicadorDto fila)
    {
        c.IndicadoresTotales++;
        switch (fila.Cambio)
        {
            case CambioIndicador.Avance: c.Avance++; c.IndicadoresComparables++; break;
            case CambioIndicador.SinCambio: c.SinCambio++; c.IndicadoresComparables++; break;
            case CambioIndicador.Disminucion: c.Disminucion++; c.IndicadoresComparables++; break;
            case CambioIndicador.CambioSinDireccion: c.CambioSinDireccion++; c.IndicadoresComparables++; break;
            default: c.InformacionInsuficiente++; break;
        }
    }
}
