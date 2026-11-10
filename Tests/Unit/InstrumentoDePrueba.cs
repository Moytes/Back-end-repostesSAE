using Back_end_RepostesSAE.Models.Dto;
using Back_end_RepostesSAE.Services;

namespace Back_end_RepostesSAE.Tests.Unit;

/// <summary>Instrumento en memoria para pruebas unitarias (datos ficticios).</summary>
internal static class InstrumentoDePrueba
{
    public const int Id = 10;
    public const int AreaA = 100, AreaB = 200;
    public const int EscOrdinal = 1, EscMenorMejor = 2, EscNominal = 3, EscIntervalo = 4, EscSinDireccion = 5, EscDicotomica = 6;
    public const int IndOrdinal = 1001, IndMenorMejor = 1002, IndNominal = 1003, IndIntervalo = 1004, IndSinDireccion = 1005,
        IndDicotomica = 2001, IndB2 = 2002;

    public static InstrumentoDto Crear() => new()
    {
        Id = Id,
        Nombre = "Prueba",
        Version = "1",
        Disponible = true,
        Escalas =
        [
            // Valores intencionalmente no consecutivos: la posición la da "orden", no el valor.
            Escala(EscOrdinal, TipoEscala.Ordinal, DireccionEscala.MayorEsMejor, (10, 1), (20, 2), (50, 3)),
            Escala(EscMenorMejor, TipoEscala.Ordinal, DireccionEscala.MenorEsMejor, (0, 1), (1, 2), (2, 3), (3, 4)),
            Escala(EscNominal, TipoEscala.Nominal, DireccionEscala.SinDireccion, (1, 1), (2, 2), (3, 3)),
            Escala(EscIntervalo, TipoEscala.Intervalo, DireccionEscala.MayorEsMejor, (0, 1), (5, 2), (10, 3)),
            Escala(EscSinDireccion, TipoEscala.Ordinal, DireccionEscala.SinDireccion, (1, 1), (2, 2)),
            Escala(EscDicotomica, TipoEscala.Dicotomica, DireccionEscala.MayorEsMejor, (0, 1), (1, 2))
        ],
        Areas =
        [
            new()
            {
                Id = AreaA, Nombre = "Área A", Orden = 1,
                Indicadores =
                [
                    Ind(IndOrdinal, AreaA, EscOrdinal, 1), Ind(IndMenorMejor, AreaA, EscMenorMejor, 2),
                    Ind(IndNominal, AreaA, EscNominal, 3), Ind(IndIntervalo, AreaA, EscIntervalo, 4),
                    Ind(IndSinDireccion, AreaA, EscSinDireccion, 5)
                ]
            },
            new()
            {
                Id = AreaB, Nombre = "Área B", Orden = 2,
                Indicadores = [Ind(IndDicotomica, AreaB, EscDicotomica, 1), Ind(IndB2, AreaB, EscOrdinal, 2)]
            }
        ]
    };

    public static EvaluacionParaComparar Eval(int id, int[] areas, params RespuestaDto[] respuestas) =>
        new(new EvaluacionCabeceraDto { Id = id, InstrumentoId = Id }, areas, respuestas);

    public static RespuestaDto R(int indicador, short valor) => new() { IndicadorId = indicador, Valor = valor };
    public static RespuestaDto NoEval(int indicador) => new() { IndicadorId = indicador, NoEvaluado = true };

    private static EscalaDto Escala(int id, string tipo, string dir, params (short Valor, int Orden)[] opciones) => new()
    {
        Id = id, Clave = $"E{id}", Tipo = tipo, Direccion = dir,
        Opciones = opciones.Select(o => new OpcionEscalaDto { EscalaId = id, Valor = o.Valor, Orden = o.Orden, Etiqueta = $"N{o.Valor}" }).ToList()
    };

    private static IndicadorDto Ind(int id, int area, int escala, int orden) =>
        new() { Id = id, AreaId = area, EscalaId = escala, Clave = $"I{id}", Descripcion = $"Indicador {id}", Orden = orden };
}
