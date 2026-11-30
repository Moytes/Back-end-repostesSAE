using Back_end_RepostesSAE.Models.Dto;

namespace Back_end_RepostesSAE.Services;

/// <summary>
/// Validación estructural de un instrumento nuevo. No juzga el contenido pedagógico (eso lo
/// valida USEBEQ); solo garantiza que la estructura permita registrar y comparar sin ambigüedad.
/// </summary>
public static class InstrumentoReglas
{
    public static readonly string[] EstadosValidacion = ["PENDIENTE", "VALIDADO", "RETIRADO"];
    private static readonly string[] Tipos = [TipoEscala.Ordinal, TipoEscala.Dicotomica, TipoEscala.Nominal, TipoEscala.Intervalo];
    private static readonly string[] Direcciones = [DireccionEscala.MayorEsMejor, DireccionEscala.MenorEsMejor, DireccionEscala.SinDireccion];

    public static Dictionary<string, string> Validar(CrearInstrumentoRequest r)
    {
        var e = new Dictionary<string, string>();
        Texto(e, "clave", r.Clave, 60);
        Texto(e, "nombre", r.Nombre, 200);
        Texto(e, "version", r.Version, 20);

        if (r.Escalas.Count == 0) e["escalas"] = "Defina al menos una escala.";
        var clavesEscala = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < r.Escalas.Count; i++)
        {
            var s = r.Escalas[i];
            var p = $"escalas[{i}]";
            Texto(e, $"{p}.clave", s.Clave, 60);
            Texto(e, $"{p}.nombre", s.Nombre, 200);
            if (!string.IsNullOrWhiteSpace(s.Clave) && !clavesEscala.Add(s.Clave.Trim()))
                e[$"{p}.clave"] = "Clave de escala repetida.";

            var tipo = s.Tipo?.Trim().ToUpperInvariant();
            var dir = string.IsNullOrWhiteSpace(s.Direccion) ? DireccionEscala.SinDireccion : s.Direccion.Trim().ToUpperInvariant();
            if (!Tipos.Contains(tipo)) e[$"{p}.tipo"] = "Use ORDINAL, DICOTOMICA, NOMINAL o INTERVALO.";
            if (!Direcciones.Contains(dir)) e[$"{p}.direccion"] = "Use MAYOR_ES_MEJOR, MENOR_ES_MEJOR o SIN_DIRECCION.";
            if (tipo == TipoEscala.Nominal && dir != DireccionEscala.SinDireccion)
                e[$"{p}.direccion"] = "Una escala nominal no tiene dirección de mejora.";

            if (tipo == TipoEscala.Dicotomica && s.Opciones.Count != 2)
                e[$"{p}.opciones"] = "Una escala dicotómica tiene exactamente dos opciones.";
            else if (s.Opciones.Count < 2)
                e[$"{p}.opciones"] = "Una escala necesita al menos dos opciones.";
            if (s.Opciones.Select(o => o.Valor).Distinct().Count() != s.Opciones.Count)
                e[$"{p}.opciones"] = "Hay valores repetidos en las opciones.";
            if (tipo == TipoEscala.Intervalo && !s.Opciones.Select(o => o.Valor).SequenceEqual(s.Opciones.Select(o => o.Valor).Order()))
                e[$"{p}.opciones"] = "En una escala de intervalo las opciones deben ir en orden numérico ascendente.";
            for (var j = 0; j < s.Opciones.Count; j++)
                Texto(e, $"{p}.opciones[{j}].etiqueta", s.Opciones[j].Etiqueta, 120);
        }

        if (r.Areas.Count == 0) e["areas"] = "Defina al menos un área.";
        var clavesArea = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var clavesIndicador = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < r.Areas.Count; i++)
        {
            var a = r.Areas[i];
            var p = $"areas[{i}]";
            Texto(e, $"{p}.clave", a.Clave, 60);
            Texto(e, $"{p}.nombre", a.Nombre, 200);
            if (!string.IsNullOrWhiteSpace(a.Clave) && !clavesArea.Add(a.Clave.Trim()))
                e[$"{p}.clave"] = "Clave de área repetida.";
            if (a.Indicadores.Count == 0) e[$"{p}.indicadores"] = "Cada área necesita al menos un indicador.";

            for (var j = 0; j < a.Indicadores.Count; j++)
            {
                var ind = a.Indicadores[j];
                var q = $"{p}.indicadores[{j}]";
                Texto(e, $"{q}.clave", ind.Clave, 60);
                Texto(e, $"{q}.descripcion", ind.Descripcion, 2000);
                if (!string.IsNullOrWhiteSpace(ind.Clave) && !clavesIndicador.Add(ind.Clave.Trim()))
                    e[$"{q}.clave"] = "Clave de indicador repetida en el instrumento.";
                if (string.IsNullOrWhiteSpace(ind.Escala) || !clavesEscala.Contains(ind.Escala.Trim()))
                    e[$"{q}.escala"] = "Indique la clave de una escala definida en el instrumento.";
            }
        }
        return e;
    }

    private static void Texto(Dictionary<string, string> e, string campo, string? valor, int max)
    {
        if (string.IsNullOrWhiteSpace(valor)) e[campo] = "Obligatorio.";
        else if (valor.Trim().Length > max) e[campo] = $"Máximo {max} caracteres.";
    }
}
