using Back_end_RepostesSAE.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Back_end_RepostesSAE.Migrations;

/// <summary>
/// Fase 3 — Evaluaciones y avance por alumno.
///
/// Módulo pedagógico (no clínico) basado en instrumentos versionados:
/// - ped_instrumentos / ped_areas / ped_escalas / ped_escala_opciones / ped_indicadores:
///   estructura del instrumento. Una versión usada por alguna evaluación queda congelada
///   (trigger), así una versión nueva nunca altera evaluaciones históricas.
/// - ped_evaluaciones / ped_evaluacion_areas / ped_respuestas / ped_evaluacion_actividades:
///   evaluaciones INICIAL/POSTERIOR por alumno con estados BORRADOR/FINALIZADA/ANULADA.
///   Las finalizadas no se editan (trigger); las correcciones se hacen con una revisión.
/// - ped_interpretaciones: interpretación pedagógica de una comparación (solo se agrega).
/// - ped_auditoria: bitácora de acciones, sin respuestas ni datos personales.
/// - ped_instrumento_historial: altas y cambios de validación/disponibilidad de instrumentos.
///
/// No crea instrumentos: los define USEBEQ. Hay un instrumento de DEMOSTRACIÓN aparte en
/// Scripts/demo-instrumento-avance.sql.
/// </summary>
[DbContext(typeof(ReportsDbContext))]
[Migration("20261110090000_AddEvaluacionesPedagogicas")]
public partial class AddEvaluacionesPedagogicas : Migration
{
    public const string UpSql = """
        -- ── Instrumentos ────────────────────────────────────────────────────────────
        CREATE TABLE ped_instrumentos (
            id                      SERIAL PRIMARY KEY,
            clave                   VARCHAR(60)  NOT NULL,
            nombre                  VARCHAR(200) NOT NULL,
            version                 VARCHAR(20)  NOT NULL,
            descripcion             TEXT,
            estado_validacion       VARCHAR(20)  NOT NULL DEFAULT 'PENDIENTE'
                                    CHECK (estado_validacion IN ('PENDIENTE','VALIDADO','RETIRADO')),
            nota_validacion         TEXT,
            validado_en             TIMESTAMPTZ,
            validado_por            UUID,
            creado_por              UUID,
            es_demostracion         BOOLEAN      NOT NULL DEFAULT FALSE,
            disponible              BOOLEAN      NOT NULL DEFAULT TRUE,
            created_at              TIMESTAMPTZ  NOT NULL DEFAULT NOW(),
            CONSTRAINT uq_ped_instrumentos_clave_version UNIQUE (clave, version),
            CONSTRAINT ck_ped_instrumentos_validado
                CHECK (estado_validacion <> 'VALIDADO' OR validado_en IS NOT NULL)
        );

        CREATE TABLE ped_areas (
            id              SERIAL PRIMARY KEY,
            instrumento_id  INT          NOT NULL REFERENCES ped_instrumentos(id),
            clave           VARCHAR(60)  NOT NULL,
            nombre          VARCHAR(200) NOT NULL,
            descripcion     TEXT,
            orden           SMALLINT     NOT NULL DEFAULT 0,
            CONSTRAINT uq_ped_areas_clave UNIQUE (instrumento_id, clave),
            CONSTRAINT uq_ped_areas_id_instr UNIQUE (id, instrumento_id)
        );

        -- tipo: ORDINAL (niveles ordenados, sin distancias iguales), DICOTOMICA (dos niveles
        -- ordenados), NOMINAL (categorías sin orden), INTERVALO (diferencia numérica válida).
        -- direccion: qué sentido es mejora. NOMINAL no tiene dirección.
        CREATE TABLE ped_escalas (
            id              SERIAL PRIMARY KEY,
            instrumento_id  INT          NOT NULL REFERENCES ped_instrumentos(id),
            clave           VARCHAR(60)  NOT NULL,
            nombre          VARCHAR(200) NOT NULL,
            tipo            VARCHAR(20)  NOT NULL
                            CHECK (tipo IN ('ORDINAL','DICOTOMICA','NOMINAL','INTERVALO')),
            direccion       VARCHAR(20)  NOT NULL DEFAULT 'SIN_DIRECCION'
                            CHECK (direccion IN ('MAYOR_ES_MEJOR','MENOR_ES_MEJOR','SIN_DIRECCION')),
            CONSTRAINT uq_ped_escalas_clave UNIQUE (instrumento_id, clave),
            CONSTRAINT uq_ped_escalas_id_instr UNIQUE (id, instrumento_id),
            CONSTRAINT ck_ped_escalas_nominal CHECK (tipo <> 'NOMINAL' OR direccion = 'SIN_DIRECCION')
        );

        -- "orden" define la posición en la escala (no el número guardado en "valor").
        CREATE TABLE ped_escala_opciones (
            id          SERIAL PRIMARY KEY,
            escala_id   INT          NOT NULL REFERENCES ped_escalas(id),
            valor       SMALLINT     NOT NULL,
            etiqueta    VARCHAR(120) NOT NULL,
            descripcion TEXT,
            orden       SMALLINT     NOT NULL,
            CONSTRAINT uq_ped_opciones_valor UNIQUE (escala_id, valor),
            CONSTRAINT uq_ped_opciones_orden UNIQUE (escala_id, orden)
        );

        CREATE TABLE ped_indicadores (
            id              SERIAL PRIMARY KEY,
            instrumento_id  INT          NOT NULL REFERENCES ped_instrumentos(id),
            area_id         INT          NOT NULL,
            escala_id       INT          NOT NULL,
            clave           VARCHAR(60)  NOT NULL,
            descripcion     TEXT         NOT NULL,
            ayuda           TEXT,
            orden           SMALLINT     NOT NULL DEFAULT 0,
            CONSTRAINT uq_ped_indicadores_clave UNIQUE (instrumento_id, clave),
            CONSTRAINT uq_ped_indicadores_id_instr UNIQUE (id, instrumento_id),
            CONSTRAINT fk_ped_indicadores_area FOREIGN KEY (area_id, instrumento_id)
                REFERENCES ped_areas(id, instrumento_id),
            CONSTRAINT fk_ped_indicadores_escala FOREIGN KEY (escala_id, instrumento_id)
                REFERENCES ped_escalas(id, instrumento_id)
        );
        CREATE INDEX idx_ped_indicadores_area ON ped_indicadores(area_id);

        -- ── Evaluaciones ────────────────────────────────────────────────────────────
        CREATE TABLE ped_evaluaciones (
            id                      SERIAL PRIMARY KEY,
            alumno_id               UUID         NOT NULL,
            instrumento_id          INT          NOT NULL REFERENCES ped_instrumentos(id),
            tipo                    VARCHAR(10)  NOT NULL CHECK (tipo IN ('INICIAL','POSTERIOR')),
            estado                  VARCHAR(12)  NOT NULL DEFAULT 'BORRADOR'
                                    CHECK (estado IN ('BORRADOR','FINALIZADA','ANULADA')),
            fecha_aplicacion        DATE         NOT NULL,
            hora_aplicacion         TIME,
            evaluacion_inicial_id   INT          REFERENCES ped_evaluaciones(id),
            revision_de_id          INT          REFERENCES ped_evaluaciones(id),
            sustituida_por_id       INT          REFERENCES ped_evaluaciones(id),
            responsable_id          UUID         NOT NULL,
            responsable_rol         VARCHAR(40)  NOT NULL,
            contexto_aplicacion     TEXT,
            apoyos_utilizados       TEXT,
            observaciones           TEXT,
            es_parcial              BOOLEAN      NOT NULL DEFAULT FALSE,
            justificacion_parcial   TEXT,
            client_request_id       UUID,
            version                 INT          NOT NULL DEFAULT 1,
            creado_por              UUID         NOT NULL,
            creado_en               TIMESTAMPTZ  NOT NULL DEFAULT NOW(),
            actualizado_por         UUID,
            actualizado_en          TIMESTAMPTZ,
            finalizado_por          UUID,
            finalizado_en           TIMESTAMPTZ,
            anulado_por             UUID,
            anulado_en              TIMESTAMPTZ,
            motivo_anulacion        TEXT,
            CONSTRAINT uq_ped_eval_id_instr UNIQUE (id, instrumento_id),
            CONSTRAINT uq_ped_eval_client_request UNIQUE (creado_por, client_request_id),
            CONSTRAINT ck_ped_eval_tipo_ref CHECK (
                (tipo = 'INICIAL'   AND evaluacion_inicial_id IS NULL) OR
                (tipo = 'POSTERIOR' AND evaluacion_inicial_id IS NOT NULL)),
            CONSTRAINT ck_ped_eval_no_self CHECK (
                evaluacion_inicial_id IS DISTINCT FROM id AND
                revision_de_id IS DISTINCT FROM id AND
                sustituida_por_id IS DISTINCT FROM id),
            CONSTRAINT ck_ped_eval_finalizada CHECK (
                estado <> 'FINALIZADA' OR (finalizado_en IS NOT NULL AND finalizado_por IS NOT NULL)),
            CONSTRAINT ck_ped_eval_anulada CHECK (
                estado <> 'ANULADA' OR (anulado_en IS NOT NULL AND anulado_por IS NOT NULL
                    AND motivo_anulacion IS NOT NULL AND length(btrim(motivo_anulacion)) > 0)),
            CONSTRAINT ck_ped_eval_parcial CHECK (
                NOT es_parcial OR (justificacion_parcial IS NOT NULL AND length(btrim(justificacion_parcial)) > 0))
        );
        CREATE INDEX idx_ped_eval_alumno ON ped_evaluaciones(alumno_id, fecha_aplicacion DESC, id DESC);
        CREATE INDEX idx_ped_eval_inicial ON ped_evaluaciones(evaluacion_inicial_id);
        -- Una sola revisión abierta por evaluación.
        CREATE UNIQUE INDEX uq_ped_eval_revision_abierta ON ped_evaluaciones(revision_de_id)
            WHERE revision_de_id IS NOT NULL AND estado = 'BORRADOR';

        CREATE TABLE ped_evaluacion_areas (
            evaluacion_id   INT NOT NULL,
            instrumento_id  INT NOT NULL,
            area_id         INT NOT NULL,
            PRIMARY KEY (evaluacion_id, area_id),
            CONSTRAINT fk_ped_eval_areas_eval FOREIGN KEY (evaluacion_id, instrumento_id)
                REFERENCES ped_evaluaciones(id, instrumento_id),
            CONSTRAINT fk_ped_eval_areas_area FOREIGN KEY (area_id, instrumento_id)
                REFERENCES ped_areas(id, instrumento_id)
        );

        -- Sin fila = indicador todavía sin registrar (solo posible en borrador).
        -- no_evaluado = TRUE: se decidió explícitamente no evaluarlo; NO equivale a cero.
        CREATE TABLE ped_respuestas (
            id              SERIAL PRIMARY KEY,
            evaluacion_id   INT      NOT NULL,
            instrumento_id  INT      NOT NULL,
            indicador_id    INT      NOT NULL,
            valor           SMALLINT,
            no_evaluado     BOOLEAN  NOT NULL DEFAULT FALSE,
            observacion     TEXT,
            evidencia       TEXT,
            CONSTRAINT uq_ped_respuestas UNIQUE (evaluacion_id, indicador_id),
            CONSTRAINT fk_ped_resp_eval FOREIGN KEY (evaluacion_id, instrumento_id)
                REFERENCES ped_evaluaciones(id, instrumento_id),
            CONSTRAINT fk_ped_resp_indicador FOREIGN KEY (indicador_id, instrumento_id)
                REFERENCES ped_indicadores(id, instrumento_id),
            CONSTRAINT ck_ped_resp_valor CHECK (
                (no_evaluado AND valor IS NULL) OR (NOT no_evaluado AND valor IS NOT NULL))
        );

        -- Actividades (asignaciones de backend-clases) relacionadas como contexto; no
        -- modifican resultados. Sin FK porque la tabla pertenece a otro servicio (igual que
        -- alumno_id); la relación se valida en el servidor.
        CREATE TABLE ped_evaluacion_actividades (
            evaluacion_id   INT NOT NULL REFERENCES ped_evaluaciones(id),
            asignacion_id   INT NOT NULL,
            PRIMARY KEY (evaluacion_id, asignacion_id)
        );

        CREATE TABLE ped_interpretaciones (
            id                      SERIAL PRIMARY KEY,
            evaluacion_posterior_id INT          NOT NULL REFERENCES ped_evaluaciones(id),
            texto                   TEXT         NOT NULL CHECK (length(btrim(texto)) > 0),
            autor_id                UUID         NOT NULL,
            autor_rol               VARCHAR(40)  NOT NULL,
            creado_en               TIMESTAMPTZ  NOT NULL DEFAULT NOW()
        );
        CREATE INDEX idx_ped_interp_eval ON ped_interpretaciones(evaluacion_posterior_id, creado_en DESC);

        CREATE TABLE ped_auditoria (
            id              BIGSERIAL PRIMARY KEY,
            evaluacion_id   INT          NOT NULL,
            accion          VARCHAR(30)  NOT NULL,
            usuario_id      UUID         NOT NULL,
            usuario_rol     VARCHAR(40),
            fecha           TIMESTAMPTZ  NOT NULL DEFAULT NOW(),
            detalle         JSONB
        );
        CREATE INDEX idx_ped_auditoria_eval ON ped_auditoria(evaluacion_id, fecha);

        -- Historial de altas y cambios de estado/validación de instrumentos.
        CREATE TABLE ped_instrumento_historial (
            id              BIGSERIAL PRIMARY KEY,
            instrumento_id  INT          NOT NULL REFERENCES ped_instrumentos(id),
            accion          VARCHAR(30)  NOT NULL,
            usuario_id      UUID         NOT NULL,
            usuario_rol     VARCHAR(40),
            fecha           TIMESTAMPTZ  NOT NULL DEFAULT NOW(),
            detalle         JSONB
        );
        CREATE INDEX idx_ped_instr_hist ON ped_instrumento_historial(instrumento_id, fecha);

        -- ── Protecciones de integridad histórica ────────────────────────────────────

        -- La estructura de un instrumento usado por alguna evaluación no se modifica.
        CREATE FUNCTION fn_ped_bloquear_instrumento_usado() RETURNS TRIGGER AS $$
        DECLARE
            v_instr INT;
        BEGIN
            IF TG_TABLE_NAME = 'ped_escala_opciones' THEN
                IF TG_OP = 'INSERT' THEN
                    SELECT instrumento_id INTO v_instr FROM ped_escalas WHERE id = NEW.escala_id;
                ELSE
                    SELECT instrumento_id INTO v_instr FROM ped_escalas WHERE id = OLD.escala_id;
                END IF;
            ELSIF TG_OP = 'INSERT' THEN
                v_instr := NEW.instrumento_id;
            ELSE
                v_instr := OLD.instrumento_id;
            END IF;

            IF EXISTS (SELECT 1 FROM ped_evaluaciones WHERE instrumento_id = v_instr) THEN
                RAISE EXCEPTION 'El instrumento % ya tiene evaluaciones registradas; publique una nueva versión en lugar de modificarlo.', v_instr
                    USING ERRCODE = 'check_violation';
            END IF;
            RETURN COALESCE(NEW, OLD);
        END;
        $$ LANGUAGE plpgsql;

        CREATE TRIGGER trg_ped_areas_congeladas BEFORE INSERT OR UPDATE OR DELETE ON ped_areas
            FOR EACH ROW EXECUTE FUNCTION fn_ped_bloquear_instrumento_usado();
        CREATE TRIGGER trg_ped_escalas_congeladas BEFORE INSERT OR UPDATE OR DELETE ON ped_escalas
            FOR EACH ROW EXECUTE FUNCTION fn_ped_bloquear_instrumento_usado();
        CREATE TRIGGER trg_ped_opciones_congeladas BEFORE INSERT OR UPDATE OR DELETE ON ped_escala_opciones
            FOR EACH ROW EXECUTE FUNCTION fn_ped_bloquear_instrumento_usado();
        CREATE TRIGGER trg_ped_indicadores_congelados BEFORE INSERT OR UPDATE OR DELETE ON ped_indicadores
            FOR EACH ROW EXECUTE FUNCTION fn_ped_bloquear_instrumento_usado();

        CREATE FUNCTION fn_ped_instrumento_congelado() RETURNS TRIGGER AS $$
        BEGIN
            IF TG_OP = 'DELETE' THEN
                IF EXISTS (SELECT 1 FROM ped_evaluaciones WHERE instrumento_id = OLD.id) THEN
                    RAISE EXCEPTION 'No se puede eliminar un instrumento con evaluaciones.'
                        USING ERRCODE = 'check_violation';
                END IF;
                RETURN OLD;
            END IF;
            IF (NEW.clave, NEW.version) IS DISTINCT FROM (OLD.clave, OLD.version)
               AND EXISTS (SELECT 1 FROM ped_evaluaciones WHERE instrumento_id = OLD.id) THEN
                RAISE EXCEPTION 'No se puede cambiar la clave o versión de un instrumento con evaluaciones.'
                    USING ERRCODE = 'check_violation';
            END IF;
            RETURN NEW;
        END;
        $$ LANGUAGE plpgsql;

        CREATE TRIGGER trg_ped_instrumento_congelado BEFORE UPDATE OR DELETE ON ped_instrumentos
            FOR EACH ROW EXECUTE FUNCTION fn_ped_instrumento_congelado();

        -- Una evaluación finalizada o anulada no se edita. Solo se permite:
        --   FINALIZADA → ANULADA (con datos de anulación) y marcarla como sustituida por una revisión.
        -- Ninguna evaluación se elimina.
        CREATE FUNCTION fn_ped_evaluacion_protegida() RETURNS TRIGGER AS $$
        BEGIN
            IF TG_OP = 'DELETE' THEN
                RAISE EXCEPTION 'Las evaluaciones no se eliminan; anúlelas con un motivo.'
                    USING ERRCODE = 'check_violation';
            END IF;

            IF OLD.estado = 'BORRADOR' THEN
                RETURN NEW;
            END IF;

            IF OLD.estado = 'ANULADA' THEN
                RAISE EXCEPTION 'La evaluación % está anulada y no puede modificarse.', OLD.id
                    USING ERRCODE = 'check_violation';
            END IF;

            -- OLD.estado = 'FINALIZADA'
            IF (NEW.alumno_id, NEW.instrumento_id, NEW.tipo, NEW.fecha_aplicacion, NEW.hora_aplicacion,
                NEW.evaluacion_inicial_id, NEW.revision_de_id, NEW.responsable_id, NEW.responsable_rol,
                NEW.contexto_aplicacion, NEW.apoyos_utilizados, NEW.observaciones, NEW.es_parcial,
                NEW.justificacion_parcial, NEW.creado_por, NEW.creado_en, NEW.finalizado_por, NEW.finalizado_en)
               IS DISTINCT FROM
               (OLD.alumno_id, OLD.instrumento_id, OLD.tipo, OLD.fecha_aplicacion, OLD.hora_aplicacion,
                OLD.evaluacion_inicial_id, OLD.revision_de_id, OLD.responsable_id, OLD.responsable_rol,
                OLD.contexto_aplicacion, OLD.apoyos_utilizados, OLD.observaciones, OLD.es_parcial,
                OLD.justificacion_parcial, OLD.creado_por, OLD.creado_en, OLD.finalizado_por, OLD.finalizado_en)
               OR NEW.estado NOT IN ('FINALIZADA','ANULADA')
               OR (OLD.sustituida_por_id IS NOT NULL AND NEW.sustituida_por_id IS DISTINCT FROM OLD.sustituida_por_id)
            THEN
                RAISE EXCEPTION 'La evaluación % está finalizada; para corregirla cree una revisión.', OLD.id
                    USING ERRCODE = 'check_violation';
            END IF;
            RETURN NEW;
        END;
        $$ LANGUAGE plpgsql;

        CREATE TRIGGER trg_ped_evaluacion_protegida BEFORE UPDATE OR DELETE ON ped_evaluaciones
            FOR EACH ROW EXECUTE FUNCTION fn_ped_evaluacion_protegida();

        -- Respuestas, áreas y actividades solo cambian mientras la evaluación es borrador.
        -- Además, el valor debe ser una opción de la escala del indicador.
        CREATE FUNCTION fn_ped_detalle_solo_borrador() RETURNS TRIGGER AS $$
        DECLARE
            v_eval INT := COALESCE(NEW.evaluacion_id, OLD.evaluacion_id);
            v_estado VARCHAR(12);
        BEGIN
            SELECT estado INTO v_estado FROM ped_evaluaciones WHERE id = v_eval;
            IF v_estado IS DISTINCT FROM 'BORRADOR' THEN
                RAISE EXCEPTION 'La evaluación % no es un borrador; su contenido no puede modificarse.', v_eval
                    USING ERRCODE = 'check_violation';
            END IF;

            -- IF anidados: PL/pgSQL no corta la evaluación y NEW.valor solo existe en ped_respuestas.
            IF TG_TABLE_NAME = 'ped_respuestas' AND TG_OP <> 'DELETE' THEN
                IF NEW.valor IS NOT NULL AND NOT EXISTS (
                    SELECT 1 FROM ped_indicadores i
                    JOIN ped_escala_opciones o ON o.escala_id = i.escala_id
                    WHERE i.id = NEW.indicador_id AND o.valor = NEW.valor
                ) THEN
                    RAISE EXCEPTION 'El valor % no pertenece a la escala del indicador %.', NEW.valor, NEW.indicador_id
                        USING ERRCODE = 'check_violation';
                END IF;
            END IF;
            RETURN COALESCE(NEW, OLD);
        END;
        $$ LANGUAGE plpgsql;

        CREATE TRIGGER trg_ped_respuestas_borrador BEFORE INSERT OR UPDATE OR DELETE ON ped_respuestas
            FOR EACH ROW EXECUTE FUNCTION fn_ped_detalle_solo_borrador();
        CREATE TRIGGER trg_ped_eval_areas_borrador BEFORE INSERT OR UPDATE OR DELETE ON ped_evaluacion_areas
            FOR EACH ROW EXECUTE FUNCTION fn_ped_detalle_solo_borrador();
        CREATE TRIGGER trg_ped_eval_actividades_borrador BEFORE INSERT OR UPDATE OR DELETE ON ped_evaluacion_actividades
            FOR EACH ROW EXECUTE FUNCTION fn_ped_detalle_solo_borrador();

        -- Interpretaciones y auditoría solo se agregan.
        CREATE FUNCTION fn_ped_solo_agregar() RETURNS TRIGGER AS $$
        BEGIN
            RAISE EXCEPTION 'Los registros de % no se modifican ni eliminan.', TG_TABLE_NAME
                USING ERRCODE = 'check_violation';
        END;
        $$ LANGUAGE plpgsql;

        CREATE TRIGGER trg_ped_interpretaciones_solo_agregar BEFORE UPDATE OR DELETE ON ped_interpretaciones
            FOR EACH ROW EXECUTE FUNCTION fn_ped_solo_agregar();
        CREATE TRIGGER trg_ped_auditoria_solo_agregar BEFORE UPDATE OR DELETE ON ped_auditoria
            FOR EACH ROW EXECUTE FUNCTION fn_ped_solo_agregar();
        CREATE TRIGGER trg_ped_instr_hist_solo_agregar BEFORE UPDATE OR DELETE ON ped_instrumento_historial
            FOR EACH ROW EXECUTE FUNCTION fn_ped_solo_agregar();
        """;

    public const string DownSql = """
        DROP TABLE IF EXISTS ped_instrumento_historial;
        DROP TABLE IF EXISTS ped_auditoria;
        DROP TABLE IF EXISTS ped_interpretaciones;
        DROP TABLE IF EXISTS ped_evaluacion_actividades;
        DROP TABLE IF EXISTS ped_respuestas;
        DROP TABLE IF EXISTS ped_evaluacion_areas;
        DROP TABLE IF EXISTS ped_evaluaciones;
        DROP TABLE IF EXISTS ped_indicadores;
        DROP TABLE IF EXISTS ped_escala_opciones;
        DROP TABLE IF EXISTS ped_escalas;
        DROP TABLE IF EXISTS ped_areas;
        DROP TABLE IF EXISTS ped_instrumentos;
        DROP FUNCTION IF EXISTS fn_ped_solo_agregar();
        DROP FUNCTION IF EXISTS fn_ped_detalle_solo_borrador();
        DROP FUNCTION IF EXISTS fn_ped_evaluacion_protegida();
        DROP FUNCTION IF EXISTS fn_ped_instrumento_congelado();
        DROP FUNCTION IF EXISTS fn_ped_bloquear_instrumento_usado();
        """;

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(UpSql);

    // Solo para revertir en entornos de desarrollo: borra el historial de evaluaciones.
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(DownSql);
}
