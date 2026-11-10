using Back_end_RepostesSAE.Models.Dto;
using Back_end_RepostesSAE.Services;
using static Back_end_RepostesSAE.Tests.Unit.InstrumentoDePrueba;

namespace Back_end_RepostesSAE.Tests.Unit;

public class AvanceComparadorTests
{
    private static ComparacionIndicadorDto Fila(List<ComparacionAreaDto> areas, int indicador) =>
        areas.SelectMany(a => a.Indicadores).Single(i => i.IndicadorId == indicador);

    [Fact]
    public void Ordinal_usa_posicion_y_no_resta_valores()
    {
        var (_, areas) = AvanceComparador.Comparar(Crear(),
            Eval(1, [AreaA], R(IndOrdinal, 10)),
            Eval(2, [AreaA], R(IndOrdinal, 50)));

        var f = Fila(areas, IndOrdinal);
        Assert.Equal(CambioIndicador.Avance, f.Cambio);
        Assert.Null(f.Diferencia); // En ordinales no se calcula diferencia numérica.
        Assert.Equal(1, f.Inicial.Posicion);
        Assert.Equal(3, f.Posterior.Posicion);
    }

    [Fact]
    public void Respeta_direccion_menor_es_mejor()
    {
        var (_, areas) = AvanceComparador.Comparar(Crear(),
            Eval(1, [AreaA], R(IndMenorMejor, 3)),
            Eval(2, [AreaA], R(IndMenorMejor, 1)));
        Assert.Equal(CambioIndicador.Avance, Fila(areas, IndMenorMejor).Cambio);

        var (_, areas2) = AvanceComparador.Comparar(Crear(),
            Eval(1, [AreaA], R(IndMenorMejor, 0)),
            Eval(2, [AreaA], R(IndMenorMejor, 2)));
        Assert.Equal(CambioIndicador.Disminucion, Fila(areas2, IndMenorMejor).Cambio);
    }

    [Fact]
    public void No_evaluado_no_se_interpreta_como_cero()
    {
        // Si "no evaluado" valiera 0, pasar a 1 en una escala cuyo nivel más bajo es 0 sería "avance".
        var (cob, areas) = AvanceComparador.Comparar(Crear(),
            Eval(1, [AreaB], NoEval(IndDicotomica), R(IndB2, 10)),
            Eval(2, [AreaB], R(IndDicotomica, 1), R(IndB2, 10)));

        var f = Fila(areas, IndDicotomica);
        Assert.Equal(CambioIndicador.InformacionInsuficiente, f.Cambio);
        Assert.Equal("NO_EVALUADO", f.Inicial.Estado);
        Assert.Contains("no evaluado", f.Motivo);
        Assert.Equal(2, cob.IndicadoresTotales);
        Assert.Equal(1, cob.IndicadoresComparables);
        Assert.Equal(1, cob.InformacionInsuficiente);
    }

    [Fact]
    public void Sin_registro_no_se_completa_automaticamente()
    {
        var (_, areas) = AvanceComparador.Comparar(Crear(),
            Eval(1, [AreaA]),
            Eval(2, [AreaA], R(IndOrdinal, 20)));
        var f = Fila(areas, IndOrdinal);
        Assert.Equal(CambioIndicador.InformacionInsuficiente, f.Cambio);
        Assert.Equal("SIN_REGISTRO", f.Inicial.Estado);
    }

    [Fact]
    public void Nominal_solo_distingue_igual_o_distinto()
    {
        var (_, igual) = AvanceComparador.Comparar(Crear(), Eval(1, [AreaA], R(IndNominal, 2)), Eval(2, [AreaA], R(IndNominal, 2)));
        var (_, distinto) = AvanceComparador.Comparar(Crear(), Eval(1, [AreaA], R(IndNominal, 1)), Eval(2, [AreaA], R(IndNominal, 3)));
        Assert.Equal(CambioIndicador.SinCambio, Fila(igual, IndNominal).Cambio);
        Assert.Equal(CambioIndicador.CambioSinDireccion, Fila(distinto, IndNominal).Cambio);
    }

    [Fact]
    public void Solo_intervalo_calcula_diferencia()
    {
        var (_, areas) = AvanceComparador.Comparar(Crear(), Eval(1, [AreaA], R(IndIntervalo, 0)), Eval(2, [AreaA], R(IndIntervalo, 10)));
        var f = Fila(areas, IndIntervalo);
        Assert.Equal(10m, f.Diferencia);
        Assert.Equal(CambioIndicador.Avance, f.Cambio);
    }

    [Fact]
    public void Sin_direccion_definida_no_califica_el_cambio()
    {
        var (_, areas) = AvanceComparador.Comparar(Crear(), Eval(1, [AreaA], R(IndSinDireccion, 1)), Eval(2, [AreaA], R(IndSinDireccion, 2)));
        Assert.Equal(CambioIndicador.CambioSinDireccion, Fila(areas, IndSinDireccion).Cambio);
    }

    [Fact]
    public void Sin_cambio_observable_cuando_el_nivel_se_mantiene()
    {
        var (cob, areas) = AvanceComparador.Comparar(Crear(), Eval(1, [AreaA], R(IndOrdinal, 20)), Eval(2, [AreaA], R(IndOrdinal, 20)));
        Assert.Equal(CambioIndicador.SinCambio, Fila(areas, IndOrdinal).Cambio);
        Assert.Equal(1, cob.SinCambio);
    }

    [Fact]
    public void Area_evaluada_solo_en_un_momento_se_reporta_como_insuficiente()
    {
        var (cob, areas) = AvanceComparador.Comparar(Crear(),
            Eval(1, [AreaA], R(IndOrdinal, 10)),
            Eval(2, [AreaA, AreaB], R(IndOrdinal, 20), R(IndDicotomica, 1), R(IndB2, 10)));

        var areaB = areas.Single(a => a.AreaId == AreaB);
        Assert.False(areaB.EvaluadaEnInicial);
        Assert.All(areaB.Indicadores, i => Assert.Equal(CambioIndicador.InformacionInsuficiente, i.Cambio));
        Assert.Contains("inicial", areaB.Indicadores[0].Motivo);
        Assert.Equal(7, cob.IndicadoresTotales);
        Assert.Equal(1, cob.IndicadoresComparables);
    }

    [Fact]
    public void Rechaza_instrumentos_distintos()
    {
        var otra = new EvaluacionParaComparar(new EvaluacionCabeceraDto { Id = 2, InstrumentoId = 99 }, [AreaA], []);
        Assert.Throws<InvalidOperationException>(() => AvanceComparador.Comparar(Crear(), Eval(1, [AreaA]), otra));
    }

    [Theory]
    [InlineData(1, DireccionEscala.MayorEsMejor, CambioIndicador.Avance)]
    [InlineData(-1, DireccionEscala.MayorEsMejor, CambioIndicador.Disminucion)]
    [InlineData(1, DireccionEscala.MenorEsMejor, CambioIndicador.Disminucion)]
    [InlineData(-1, DireccionEscala.MenorEsMejor, CambioIndicador.Avance)]
    [InlineData(0, DireccionEscala.MenorEsMejor, CambioIndicador.SinCambio)]
    [InlineData(1, DireccionEscala.SinDireccion, CambioIndicador.CambioSinDireccion)]
    public void Clasificar_respeta_direccion(int signo, string direccion, string esperado) =>
        Assert.Equal(esperado, AvanceComparador.Clasificar(signo, direccion));
}
