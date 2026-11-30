-- ============================================================================
-- INSTRUMENTO DE DEMOSTRACIÓN — Evaluaciones y avance por alumno (fase 3)
--
-- ⚠ NO ES UN INSTRUMENTO OFICIAL NI ESTÁ VALIDADO POR USEBEQ.
--   Sirve solo para probar el módulo. Sus áreas, indicadores, escalas y dirección de
--   mejora son ejemplos de estructura, no criterios pedagógicos aprobados.
--   Queda marcado con es_demostracion = TRUE y estado_validacion = 'PENDIENTE', y la
--   interfaz lo muestra como "DEMOSTRACIÓN".
--
-- Requiere la migración 20261110090000_AddEvaluacionesPedagogicas.
-- Idempotente: si ya existe la clave/versión no hace nada.
-- Para retirarlo de nuevas evaluaciones:
--   UPDATE ped_instrumentos SET disponible = FALSE WHERE clave = 'DEMO-AVANCE';
-- ============================================================================

DO $$
DECLARE
    v_instr INT;
    v_area_lec INT;
    v_area_mat INT;
    v_esc_niv INT;
    v_esc_dic INT;
    v_esc_apoyo INT;
BEGIN
    IF EXISTS (SELECT 1 FROM ped_instrumentos WHERE clave = 'DEMO-AVANCE' AND version = '0.1-demo') THEN
        RAISE NOTICE 'El instrumento de demostración ya existe.';
        RETURN;
    END IF;

    INSERT INTO ped_instrumentos (clave, nombre, version, descripcion, estado_validacion, nota_validacion, es_demostracion)
    VALUES ('DEMO-AVANCE', 'Instrumento de demostración (no oficial)', '0.1-demo',
            'Ejemplo para probar el registro y la comparación de evaluaciones. No usar para decisiones pedagógicas.',
            'PENDIENTE', 'Datos de demostración. USEBEQ debe definir y validar el instrumento real.', TRUE)
    RETURNING id INTO v_instr;

    INSERT INTO ped_areas (instrumento_id, clave, nombre, descripcion, orden)
    VALUES (v_instr, 'LECTURA', 'Lectura (demostración)', 'Área de ejemplo.', 1) RETURNING id INTO v_area_lec;
    INSERT INTO ped_areas (instrumento_id, clave, nombre, descripcion, orden)
    VALUES (v_instr, 'MATEMATICAS', 'Pensamiento matemático (demostración)', 'Área de ejemplo.', 2) RETURNING id INTO v_area_mat;

    -- Escala ordinal: los niveles están ordenados pero la distancia entre ellos no es igual.
    INSERT INTO ped_escalas (instrumento_id, clave, nombre, tipo, direccion)
    VALUES (v_instr, 'NIVEL_LOGRO', 'Nivel de logro (ejemplo)', 'ORDINAL', 'MAYOR_ES_MEJOR') RETURNING id INTO v_esc_niv;
    INSERT INTO ped_escala_opciones (escala_id, valor, etiqueta, descripcion, orden) VALUES
        (v_esc_niv, 1, 'Aún no lo realiza', 'No se observa la conducta descrita.', 1),
        (v_esc_niv, 2, 'Lo realiza con apoyo', 'Lo realiza con ayuda del docente.', 2),
        (v_esc_niv, 3, 'Lo realiza con apoyo mínimo', 'Requiere indicaciones breves.', 3),
        (v_esc_niv, 4, 'Lo realiza de forma autónoma', 'Lo realiza sin ayuda.', 4);

    INSERT INTO ped_escalas (instrumento_id, clave, nombre, tipo, direccion)
    VALUES (v_instr, 'SI_NO', 'Lo realiza / No lo realiza (ejemplo)', 'DICOTOMICA', 'MAYOR_ES_MEJOR') RETURNING id INTO v_esc_dic;
    INSERT INTO ped_escala_opciones (escala_id, valor, etiqueta, orden) VALUES
        (v_esc_dic, 0, 'No lo realiza', 1),
        (v_esc_dic, 1, 'Lo realiza', 2);

    -- Ejemplo de escala donde un número MENOR es mejor (menos apoyo requerido).
    INSERT INTO ped_escalas (instrumento_id, clave, nombre, tipo, direccion)
    VALUES (v_instr, 'APOYO', 'Apoyo requerido (ejemplo)', 'ORDINAL', 'MENOR_ES_MEJOR') RETURNING id INTO v_esc_apoyo;
    INSERT INTO ped_escala_opciones (escala_id, valor, etiqueta, orden) VALUES
        (v_esc_apoyo, 0, 'Sin apoyo', 1),
        (v_esc_apoyo, 1, 'Apoyo verbal', 2),
        (v_esc_apoyo, 2, 'Apoyo con modelado', 3),
        (v_esc_apoyo, 3, 'Apoyo físico o total', 4);

    INSERT INTO ped_indicadores (instrumento_id, area_id, escala_id, clave, descripcion, ayuda, orden) VALUES
        (v_instr, v_area_lec, v_esc_niv,   'LEC-01', 'Identifica las letras de su nombre.', 'Ejemplo de indicador.', 1),
        (v_instr, v_area_lec, v_esc_niv,   'LEC-02', 'Sigue la lectura de un texto breve señalando con el dedo.', NULL, 2),
        (v_instr, v_area_lec, v_esc_dic,   'LEC-03', 'Responde a una pregunta sobre un cuento leído en voz alta.', NULL, 3),
        (v_instr, v_area_mat, v_esc_niv,   'MAT-01', 'Cuenta colecciones de hasta 10 objetos.', NULL, 1),
        (v_instr, v_area_mat, v_esc_apoyo, 'MAT-02', 'Apoyo que requiere para resolver un problema de agregar.', NULL, 2);

    RAISE NOTICE 'Instrumento de demostración creado con id %', v_instr;
END $$;
