using Back_end_RepostesSAE.Models.Dto;
using Back_end_RepostesSAE.Services;

namespace Back_end_RepostesSAE.Tests.Unit;

public class CieComparadorTests
{
    [Fact]
    public void Sin_respuesta_no_se_interpreta_como_no_logrado()
    {
        Assert.Equal(CieCambio.SinDato, CieComparador.ClasificarCambio(null,
            new CieRespuestaComparableDto { Logrado = true }));
    }

    [Fact]
    public void Menor_ayuda_es_transicion_favorable_y_conserva_la_escala()
    {
        Assert.Equal(CieCambio.Mejoro, CieComparador.ClasificarCambio(
            new CieRespuestaComparableDto { Logrado = true, NivelAyuda = 3 },
            new CieRespuestaComparableDto { Logrado = true, NivelAyuda = 1 }));
    }

    [Fact]
    public void Comparacion_conserva_cobertura_sin_puntaje_global_ni_promedio_ordinal()
    {
        var antes = new CieEvaluacionInfoDto { Id = 1 };
        var despues = new CieEvaluacionInfoDto { Id = 2 };
        var catalogo = new List<CieIndicadorDto> { new() {
            Id = 10, Subindicadores = [new() { Id = 11 }, new() { Id = 12 }]
        }};
        var respuestas = new List<CieRespuestaComparableDto> {
            new() { EvaluacionId = 1, SubindicadorId = 11, Logrado = false, NivelAyuda = 3 },
            new() { EvaluacionId = 2, SubindicadorId = 11, Logrado = true, NivelAyuda = 1 }
        };
        var resultado = CieComparador.Comparar(antes, despues, catalogo, respuestas);
        Assert.Equal(2, resultado.Resumen.TotalSubindicadores);
        Assert.Equal(1, resultado.Resumen.SinDato);
        Assert.Equal(1, resultado.Resumen.Mejoraron);
        Assert.Null(resultado.Resumen.DiferenciaPuntos);
        Assert.Null(resultado.Resumen.PromedioAyudaAntes);
        Assert.Null(resultado.Resumen.PorcentajeAntes);
        Assert.Null(resultado.Indicadores[0].Subindicadores[1].LogradoAntes);
    }

    [Fact]
    public void Logrado_true_a_false_clasifica_como_empeoro()
    {
        Assert.Equal(CieCambio.Empeoro, CieComparador.ClasificarCambio(
            new CieRespuestaComparableDto { Logrado = true, NivelAyuda = 1 },
            new CieRespuestaComparableDto { Logrado = false, NivelAyuda = 1 }));
    }

    [Fact]
    public void Mayor_ayuda_con_mismo_logro_clasifica_como_empeoro()
    {
        Assert.Equal(CieCambio.Empeoro, CieComparador.ClasificarCambio(
            new CieRespuestaComparableDto { Logrado = true, NivelAyuda = 1 },
            new CieRespuestaComparableDto { Logrado = true, NivelAyuda = 3 }));
    }

    [Fact]
    public void Mismo_logro_y_misma_ayuda_clasifica_como_sin_cambio()
    {
        Assert.Equal(CieCambio.SinCambio, CieComparador.ClasificarCambio(
            new CieRespuestaComparableDto { Logrado = true, NivelAyuda = 2 },
            new CieRespuestaComparableDto { Logrado = true, NivelAyuda = 2 }));
    }

    [Fact]
    public void Respuestas_vacias_en_ambos_o_sin_datos_clasifica_como_sin_dato()
    {
        Assert.Equal(CieCambio.SinDato, CieComparador.ClasificarCambio(null, null));
        Assert.Equal(CieCambio.SinDato, CieComparador.ClasificarCambio(
            new CieRespuestaComparableDto { Logrado = null, NivelAyuda = null },
            new CieRespuestaComparableDto { Logrado = null, NivelAyuda = null }));
    }

    [Theory]
    [InlineData(null, CieMomento.Inicial)]
    [InlineData("   ", CieMomento.Inicial)]
    [InlineData("seguimiento", CieMomento.Seguimiento)]
    [InlineData(" FINAL ", CieMomento.Final)]
    [InlineData("OTRO", null)]
    public void CieMomento_normalizar_valida_valores(string? entrada, string? esperado)
    {
        Assert.Equal(esperado, CieMomento.Normalizar(entrada));
    }
}
