using Back_end_RepostesSAE.Models.Dto;

namespace Back_end_RepostesSAE.Services;

/// <summary>
/// Reglas de negocio de las evaluaciones pedagógicas que no dependen de la base de datos.
/// Devuelven errores por campo (clave = nombre del campo en el formulario).
/// </summary>
public static class EvaluacionPedagogicaReglas
{
    public const int MaxTexto = 4000;
    public const int MaxMotivo = 1000;

    /// <summary>
    /// Valida el contenido de un borrador (crear o actualizar). No exige completitud: eso se
    /// verifica al finalizar.
    /// </summary>
    public static Dictionary<string, string> ValidarBorrador(
        GuardarEvaluacionRequest req,
        string tipo,
        InstrumentoDto instrumento,
        EvaluacionCabeceraDto? inicialReferencia,
        Guid alumnoId,
        DateOnly hoy)
    {
        var e = new Dictionary<string, string>();

        // Una posterior puede usar un instrumento retirado de nuevas altas: debe ser el de su inicial.
        if (tipo == TipoEvaluacionPed.Inicial && (!instrumento.Disponible || instrumento.EstadoValidacion == "RETIRADO"))
            e["instrumentoId"] = "El instrumento no está disponible para nuevas evaluaciones.";

        if (req.FechaAplicacion is not { } fecha)
            e["fechaAplicacion"] = "Indique la fecha de aplicación.";
        else if (fecha > hoy)
            e["fechaAplicacion"] = "La fecha de aplicación no puede ser futura.";

        if (tipo == TipoEvaluacionPed.Posterior)
        {
            foreach (var (campo, msg) in ValidarReferenciaInicial(inicialReferencia, alumnoId, req.FechaAplicacion, req.HoraAplicacion))
                e.TryAdd(campo, msg);
        }

        var areasInstrumento = instrumento.Areas.ToDictionary(a => a.Id);
        var areaIds = req.AreaIds.Distinct().ToList();
        if (areaIds.Count == 0)
            e["areaIds"] = "Seleccione al menos un área a evaluar.";
        else if (areaIds.Any(id => !areasInstrumento.ContainsKey(id)))
            e["areaIds"] = "Hay áreas que no pertenecen al instrumento.";

        var indicadores = instrumento.Areas.SelectMany(a => a.Indicadores).ToDictionary(i => i.Id);
        var escalas = instrumento.Escalas.ToDictionary(s => s.Id);
        var vistos = new HashSet<int>();
        foreach (var r in req.Respuestas)
        {
            var campo = $"respuestas.{r.IndicadorId}";
            if (!vistos.Add(r.IndicadorId))
            {
                e.TryAdd(campo, "El indicador está repetido.");
                continue;
            }
            if (!indicadores.TryGetValue(r.IndicadorId, out var ind))
            {
                e.TryAdd(campo, "El indicador no pertenece al instrumento.");
                continue;
            }
            if (!areaIds.Contains(ind.AreaId))
            {
                e.TryAdd(campo, "El indicador pertenece a un área no seleccionada.");
                continue;
            }
            if (r.NoEvaluado && r.Valor != null)
            {
                e.TryAdd(campo, "Un indicador marcado como «No evaluado» no lleva nivel observado.");
                continue;
            }
            if (!r.NoEvaluado && r.Valor == null)
            {
                e.TryAdd(campo, "Seleccione un nivel observado o marque «No evaluado».");
                continue;
            }
            if (r.Valor is { } v && !escalas[ind.EscalaId].Opciones.Any(o => o.Valor == v))
                e.TryAdd(campo, "El nivel no corresponde a la escala del indicador.");
            if (Largo(r.Observacion) > MaxTexto || Largo(r.Evidencia) > MaxTexto)
                e.TryAdd(campo, $"Las observaciones y evidencias admiten hasta {MaxTexto} caracteres.");
        }

        if (Largo(req.ContextoAplicacion) > MaxTexto) e["contextoAplicacion"] = $"Máximo {MaxTexto} caracteres.";
        if (Largo(req.ApoyosUtilizados) > MaxTexto) e["apoyosUtilizados"] = $"Máximo {MaxTexto} caracteres.";
        if (Largo(req.Observaciones) > MaxTexto) e["observaciones"] = $"Máximo {MaxTexto} caracteres.";
        if (Largo(req.JustificacionParcial) > MaxTexto) e["justificacionParcial"] = $"Máximo {MaxTexto} caracteres.";

        return e;
    }

    /// <summary>
    /// La posterior debe referenciar una inicial FINALIZADA, vigente (no sustituida por una
    /// revisión) y del mismo alumno, aplicada antes.
    /// </summary>
    public static IEnumerable<(string Campo, string Mensaje)> ValidarReferenciaInicial(
        EvaluacionCabeceraDto? inicial, Guid alumnoId, DateOnly? fecha, TimeOnly? hora)
    {
        const string campo = "evaluacionInicialId";
        if (inicial == null)
        {
            yield return (campo, "La evaluación posterior requiere una evaluación inicial de referencia.");
            yield break;
        }
        if (inicial.AlumnoId != alumnoId)
        {
            yield return (campo, "La evaluación inicial no corresponde a este alumno.");
            yield break;
        }
        if (inicial.Tipo != TipoEvaluacionPed.Inicial)
        {
            yield return (campo, "La referencia debe ser una evaluación inicial.");
            yield break;
        }
        if (inicial.Estado != EstadoEvaluacionPed.Finalizada)
        {
            yield return (campo, "La evaluación inicial de referencia debe estar finalizada.");
            yield break;
        }
        if (inicial.SustituidaPorId != null)
        {
            yield return (campo, "La evaluación inicial fue corregida; use su revisión vigente.");
            yield break;
        }
        if (fecha is { } f)
        {
            if (f < inicial.FechaAplicacion)
                yield return ("fechaAplicacion", "La fecha de la evaluación posterior no puede ser anterior a la inicial.");
            else if (f == inicial.FechaAplicacion && hora is { } h && inicial.HoraAplicacion is { } hi && h <= hi)
                yield return ("horaAplicacion", "Si se aplica el mismo día, la hora debe ser posterior a la de la evaluación inicial.");
        }
    }

    /// <summary>
    /// Requisitos para finalizar: cada indicador de las áreas seleccionadas debe tener un
    /// nivel o estar marcado explícitamente como «No evaluado» (no se completan respuestas
    /// automáticamente); al menos uno debe tener nivel; si hay no evaluados, la evaluación es
    /// parcial y requiere justificación.
    /// </summary>
    public static (Dictionary<string, string> Errores, bool EsParcial) ValidarFinalizacion(
        InstrumentoDto instrumento,
        IReadOnlyCollection<int> areaIds,
        IReadOnlyList<RespuestaDto> respuestas,
        string? justificacionParcial)
    {
        var e = new Dictionary<string, string>();
        if (areaIds.Count == 0)
        {
            e["areaIds"] = "Seleccione al menos un área a evaluar.";
            return (e, false);
        }

        var porIndicador = respuestas.ToDictionary(r => r.IndicadorId);
        var esperados = instrumento.Areas
            .Where(a => areaIds.Contains(a.Id))
            .SelectMany(a => a.Indicadores)
            .ToList();

        var sinRegistrar = esperados.Where(i => !porIndicador.ContainsKey(i.Id)).ToList();
        foreach (var ind in sinRegistrar)
            e[$"respuestas.{ind.Id}"] = "Registre un nivel o marque «No evaluado».";
        if (sinRegistrar.Count > 0)
            e["respuestas"] = $"Faltan {sinRegistrar.Count} indicador(es) por registrar. Ninguna respuesta se completa automáticamente.";

        var evaluados = esperados.Count(i => porIndicador.TryGetValue(i.Id, out var r) && !r.NoEvaluado && r.Valor != null);
        var noEvaluados = esperados.Count(i => porIndicador.TryGetValue(i.Id, out var r) && r.NoEvaluado);

        if (sinRegistrar.Count == 0 && evaluados == 0)
            e["respuestas"] = "No se puede finalizar una evaluación sin ningún indicador evaluado.";

        var esParcial = noEvaluados > 0;
        if (esParcial && string.IsNullOrWhiteSpace(justificacionParcial))
            e["justificacionParcial"] = $"La evaluación es parcial ({noEvaluados} indicador(es) no evaluados). Justifique por qué.";

        return (e, esParcial);
    }

    public static string? ValidarMotivoAnulacion(string? motivo)
    {
        if (string.IsNullOrWhiteSpace(motivo)) return "Indique el motivo de la anulación.";
        if (motivo.Trim().Length < 10) return "Describa el motivo con al menos 10 caracteres.";
        if (motivo.Length > MaxMotivo) return $"El motivo admite hasta {MaxMotivo} caracteres.";
        return null;
    }

    private static int Largo(string? s) => s?.Length ?? 0;
}
