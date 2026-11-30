using Back_end_RepostesSAE.Models.Dto;
using Back_end_RepostesSAE.Services;
using Microsoft.Extensions.Configuration;
using static Back_end_RepostesSAE.Tests.Unit.InstrumentoDePrueba;

namespace Back_end_RepostesSAE.Tests.Unit;

public class ReglasTests
{
    private static readonly Guid Alumno = Guid.NewGuid();
    private static readonly DateOnly Hoy = new(2026, 11, 9);

    private static GuardarEvaluacionRequest Req(params RespuestaDto[] r) => new()
    {
        AlumnoId = Alumno,
        FechaAplicacion = Hoy,
        AreaIds = [AreaA],
        Respuestas = r.ToList()
    };

    private static EvaluacionCabeceraDto Inicial(string estado = EstadoEvaluacionPed.Finalizada, Guid? alumno = null) => new()
    {
        Id = 1, AlumnoId = alumno ?? Alumno, InstrumentoId = Id, Tipo = TipoEvaluacionPed.Inicial, Estado = estado,
        FechaAplicacion = Hoy.AddDays(-30), HoraAplicacion = new TimeOnly(10, 0)
    };

    [Fact]
    public void Rechaza_fecha_futura()
    {
        var req = Req();
        req.FechaAplicacion = Hoy.AddDays(1);
        var e = EvaluacionPedagogicaReglas.ValidarBorrador(req, TipoEvaluacionPed.Inicial, Crear(), null, Alumno, Hoy);
        Assert.Contains("fechaAplicacion", e.Keys);
    }

    [Fact]
    public void Posterior_requiere_inicial()
    {
        var e = EvaluacionPedagogicaReglas.ValidarBorrador(Req(), TipoEvaluacionPed.Posterior, Crear(), null, Alumno, Hoy);
        Assert.Contains("evaluacionInicialId", e.Keys);
    }

    [Fact]
    public void Posterior_rechaza_inicial_de_otro_alumno_borrador_o_sustituida()
    {
        Assert.NotEmpty(EvaluacionPedagogicaReglas.ValidarReferenciaInicial(Inicial(alumno: Guid.NewGuid()), Alumno, Hoy, null));
        Assert.NotEmpty(EvaluacionPedagogicaReglas.ValidarReferenciaInicial(Inicial(EstadoEvaluacionPed.Borrador), Alumno, Hoy, null));
        Assert.NotEmpty(EvaluacionPedagogicaReglas.ValidarReferenciaInicial(Inicial(EstadoEvaluacionPed.Anulada), Alumno, Hoy, null));
        var sustituida = Inicial();
        sustituida.SustituidaPorId = 5;
        Assert.NotEmpty(EvaluacionPedagogicaReglas.ValidarReferenciaInicial(sustituida, Alumno, Hoy, null));
        Assert.Empty(EvaluacionPedagogicaReglas.ValidarReferenciaInicial(Inicial(), Alumno, Hoy, null));
    }

    [Fact]
    public void Posterior_no_puede_ser_anterior_a_la_inicial()
    {
        var ini = Inicial();
        var errores = EvaluacionPedagogicaReglas.ValidarReferenciaInicial(ini, Alumno, ini.FechaAplicacion.AddDays(-1), null).ToList();
        Assert.Contains(errores, x => x.Campo == "fechaAplicacion");
    }

    [Fact]
    public void Mismo_dia_exige_hora_posterior()
    {
        var ini = Inicial();
        Assert.Contains(EvaluacionPedagogicaReglas.ValidarReferenciaInicial(ini, Alumno, ini.FechaAplicacion, new TimeOnly(9, 0)),
            x => x.Campo == "horaAplicacion");
        Assert.Empty(EvaluacionPedagogicaReglas.ValidarReferenciaInicial(ini, Alumno, ini.FechaAplicacion, new TimeOnly(11, 0)));
    }

    [Fact]
    public void Rechaza_valor_fuera_de_escala_y_no_evaluado_con_valor()
    {
        var e = EvaluacionPedagogicaReglas.ValidarBorrador(
            Req(R(IndOrdinal, 99), new RespuestaDto { IndicadorId = IndMenorMejor, Valor = 1, NoEvaluado = true }),
            TipoEvaluacionPed.Inicial, Crear(), null, Alumno, Hoy);
        Assert.Contains($"respuestas.{IndOrdinal}", e.Keys);
        Assert.Contains($"respuestas.{IndMenorMejor}", e.Keys);
    }

    [Fact]
    public void Rechaza_indicador_de_area_no_seleccionada()
    {
        var e = EvaluacionPedagogicaReglas.ValidarBorrador(Req(R(IndDicotomica, 1)), TipoEvaluacionPed.Inicial, Crear(), null, Alumno, Hoy);
        Assert.Contains($"respuestas.{IndDicotomica}", e.Keys);
    }

    [Fact]
    public void Instrumento_no_disponible_no_admite_nuevas_iniciales()
    {
        var instr = Crear();
        instr.Disponible = false;
        Assert.Contains("instrumentoId", EvaluacionPedagogicaReglas.ValidarBorrador(Req(), TipoEvaluacionPed.Inicial, instr, null, Alumno, Hoy).Keys);
    }

    [Fact]
    public void Finalizar_exige_registrar_todos_los_indicadores()
    {
        var (e, _) = EvaluacionPedagogicaReglas.ValidarFinalizacion(Crear(), [AreaB], [R(IndDicotomica, 1)], null);
        Assert.Contains($"respuestas.{IndB2}", e.Keys);
    }

    [Fact]
    public void Finalizar_rechaza_si_ningun_indicador_fue_evaluado()
    {
        var (e, _) = EvaluacionPedagogicaReglas.ValidarFinalizacion(Crear(), [AreaB], [NoEval(IndDicotomica), NoEval(IndB2)], "motivo");
        Assert.Contains("respuestas", e.Keys);
        Assert.Contains("ningún indicador evaluado", e["respuestas"]);
    }

    [Fact]
    public void Finalizar_parcial_exige_justificacion()
    {
        var (sin, parcial) = EvaluacionPedagogicaReglas.ValidarFinalizacion(Crear(), [AreaB], [R(IndDicotomica, 1), NoEval(IndB2)], " ");
        Assert.True(parcial);
        Assert.Contains("justificacionParcial", sin.Keys);

        var (con, _) = EvaluacionPedagogicaReglas.ValidarFinalizacion(Crear(), [AreaB], [R(IndDicotomica, 1), NoEval(IndB2)], "El alumno se retiró antes de terminar.");
        Assert.Empty(con);
    }

    [Fact]
    public void Finalizar_completa_no_es_parcial()
    {
        var (e, parcial) = EvaluacionPedagogicaReglas.ValidarFinalizacion(Crear(), [AreaB], [R(IndDicotomica, 0), R(IndB2, 10)], null);
        Assert.Empty(e);
        Assert.False(parcial);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("corto")]
    public void Anular_exige_motivo(string? motivo) =>
        Assert.NotNull(EvaluacionPedagogicaReglas.ValidarMotivoAnulacion(motivo));

    [Fact]
    public void Perfiles_por_defecto_no_incluyen_consulta_institucional()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection([]).Build();
        var opciones = AccesoAvanceService.Cargar(config);
        Assert.True(opciones.Perfiles["DOCENTE"].Registrar);
        Assert.True(opciones.Perfiles["ESPECIALISTA"].Registrar);
        Assert.False(opciones.Perfiles.ContainsKey("ADMIN"));
        Assert.False(opciones.Perfiles.ContainsKey("TUTOR"));
    }
}
