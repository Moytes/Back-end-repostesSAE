-- Bases compartidas con historial EF en snake_case. Ejecutar con ON_ERROR_STOP.
BEGIN;
SET LOCAL lock_timeout = '10s';
ALTER TABLE cie_evaluaciones
    ADD COLUMN IF NOT EXISTS momento varchar(20) NOT NULL DEFAULT 'INICIAL'
        CONSTRAINT ck_cie_evaluaciones_momento CHECK (momento IN ('INICIAL','SEGUIMIENTO','FINAL')),
    ADD COLUMN IF NOT EXISTS evaluacion_base_id int
        CONSTRAINT fk_cie_evaluaciones_base REFERENCES cie_evaluaciones(id) ON DELETE SET NULL;
DO $migration$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid='cie_evaluaciones'::regclass AND conname='ck_cie_evaluaciones_base_no_self') THEN
        ALTER TABLE cie_evaluaciones ADD CONSTRAINT ck_cie_evaluaciones_base_no_self
            CHECK (evaluacion_base_id IS NULL OR evaluacion_base_id<>id);
    END IF;
END $migration$;
CREATE INDEX IF NOT EXISTS idx_cie_eval_base ON cie_evaluaciones(evaluacion_base_id);
ALTER TABLE cie_evaluaciones ADD COLUMN IF NOT EXISTS client_request_id uuid;
CREATE UNIQUE INDEX IF NOT EXISTS ux_cie_eval_request ON cie_evaluaciones(evaluador_id,client_request_id);
INSERT INTO "__EFMigrationsHistory"(migration_id,product_version) VALUES
    ('20261109120000_AddCieMomentoEvaluacion','10.0.5'),
    ('20261120090000_AddCieCaptureRequest','10.0.5')
ON CONFLICT (migration_id) DO NOTHING;
COMMIT;
