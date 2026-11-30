using Back_end_RepostesSAE.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Back_end_RepostesSAE.Migrations;

/// <summary>
/// Evaluaciones CIE antes/después: cada evaluación se marca como INICIAL, SEGUIMIENTO o FINAL
/// y las de seguimiento/final se ligan a la evaluación base contra la que se comparan.
/// Las evaluaciones existentes quedan como INICIAL.
/// </summary>
[DbContext(typeof(ReportsDbContext))]
[Migration("20261109120000_AddCieMomentoEvaluacion")]
public partial class AddCieMomentoEvaluacion : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE cie_evaluaciones
                ADD COLUMN momento VARCHAR(20) NOT NULL DEFAULT 'INICIAL'
                    CONSTRAINT ck_cie_evaluaciones_momento
                    CHECK (momento IN ('INICIAL','SEGUIMIENTO','FINAL')),
                ADD COLUMN evaluacion_base_id INT
                    CONSTRAINT fk_cie_evaluaciones_base
                    REFERENCES cie_evaluaciones(id) ON DELETE SET NULL,
                ADD CONSTRAINT ck_cie_evaluaciones_base_no_self
                    CHECK (evaluacion_base_id IS NULL OR evaluacion_base_id <> id);

            CREATE INDEX idx_cie_eval_base ON cie_evaluaciones(evaluacion_base_id);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP INDEX IF EXISTS idx_cie_eval_base;
            ALTER TABLE cie_evaluaciones
                DROP CONSTRAINT IF EXISTS ck_cie_evaluaciones_base_no_self,
                DROP COLUMN IF EXISTS evaluacion_base_id,
                DROP COLUMN IF EXISTS momento;
            """);
    }
}
