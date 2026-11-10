using Back_end_RepostesSAE.Models.Dto;
using Back_end_RepostesSAE.Services;

namespace Back_end_RepostesSAE.Tests.Unit;

public class InstrumentoReglasTests
{
    internal static CrearInstrumentoRequest Valido() => new()
    {
        Clave = "PRUEBA", Nombre = "Instrumento de prueba", Version = "1.0",
        Escalas =
        [
            new() { Clave = "NIV", Nombre = "Nivel", Tipo = "ORDINAL", Direccion = "MAYOR_ES_MEJOR",
                Opciones = [new() { Valor = 1, Etiqueta = "Bajo" }, new() { Valor = 2, Etiqueta = "Alto" }] }
        ],
        Areas = [new() { Clave = "A", Nombre = "Área", Indicadores = [new() { Clave = "A1", Descripcion = "Hace algo", Escala = "NIV" }] }]
    };

    [Fact]
    public void Estructura_valida_no_tiene_errores() => Assert.Empty(InstrumentoReglas.Validar(Valido()));

    [Fact]
    public void Nominal_no_admite_direccion()
    {
        var r = Valido();
        r.Escalas[0].Tipo = "NOMINAL";
        Assert.Contains("escalas[0].direccion", InstrumentoReglas.Validar(r).Keys);
    }

    [Fact]
    public void Dicotomica_exige_dos_opciones()
    {
        var r = Valido();
        r.Escalas[0].Tipo = "DICOTOMICA";
        r.Escalas[0].Opciones.Add(new() { Valor = 3, Etiqueta = "Otro" });
        Assert.Contains("escalas[0].opciones", InstrumentoReglas.Validar(r).Keys);
    }

    [Fact]
    public void Rechaza_valores_repetidos_y_escala_inexistente()
    {
        var r = Valido();
        r.Escalas[0].Opciones[1].Valor = 1;
        r.Areas[0].Indicadores[0].Escala = "NOEXISTE";
        var e = InstrumentoReglas.Validar(r);
        Assert.Contains("escalas[0].opciones", e.Keys);
        Assert.Contains("areas[0].indicadores[0].escala", e.Keys);
    }

    [Fact]
    public void Rechaza_claves_de_indicador_repetidas_y_areas_vacias()
    {
        var r = Valido();
        r.Areas.Add(new() { Clave = "B", Nombre = "Otra", Indicadores = [new() { Clave = "a1", Descripcion = "x", Escala = "NIV" }] });
        r.Areas.Add(new() { Clave = "C", Nombre = "Vacía" });
        var e = InstrumentoReglas.Validar(r);
        Assert.Contains("areas[1].indicadores[0].clave", e.Keys);
        Assert.Contains("areas[2].indicadores", e.Keys);
    }

    [Fact]
    public void Intervalo_exige_orden_ascendente()
    {
        var r = Valido();
        r.Escalas[0].Tipo = "INTERVALO";
        r.Escalas[0].Opciones = [new() { Valor = 5, Etiqueta = "5" }, new() { Valor = 0, Etiqueta = "0" }];
        Assert.Contains("escalas[0].opciones", InstrumentoReglas.Validar(r).Keys);
    }
}
