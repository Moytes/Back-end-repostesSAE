using Back_end_RepostesSAE.Models.Dto;
using Back_end_RepostesSAE.Services;
using QuestPDF.Infrastructure;

namespace Back_end_RepostesSAE.Tests.Unit;

public class ExpedientePdfTests
{
    [Fact]
    public void Genera_pdf_con_y_sin_avance_pedagogico()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var servicio = new ExpedientePdfService();
        var baseDto = new ExpedienteDto { Alumno = new ExpedienteAlumnoDto { Id = Guid.NewGuid(), NombreCompleto = "Ana Prueba" } };

        var sinAvance = servicio.Build(baseDto);

        baseDto.AvancePedagogico = new ResumenAvanceDto
        {
            EvaluacionesFinalizadas = 2,
            CumplimientoActividades = new() { Asignadas = 3, Completadas = 2 },
            PorInstrumento =
            [
                new()
                {
                    Instrumento = new() { Nombre = "Demo", Version = "0.1", EsDemostracion = true, EstadoValidacion = "PENDIENTE" },
                    UltimaComparacion = new() { InicialFecha = new(2026, 9, 1), PosteriorFecha = new(2026, 11, 1) },
                    Cobertura = new() { IndicadoresTotales = 3, IndicadoresComparables = 2, Avance = 1, SinCambio = 1, InformacionInsuficiente = 1 },
                    EvolucionPorArea =
                    [
                        new() { Nombre = "Lectura", Puntos = [new() { PosteriorFecha = new(2026, 11, 1), Cobertura = new() { IndicadoresTotales = 3, IndicadoresComparables = 2, Avance = 1 } }] }
                    ]
                }
            ]
        };
        var conAvance = servicio.Build(baseDto);

        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(conAvance, 0, 4));
        Assert.True(conAvance.Length > sinAvance.Length);
    }
}
