using Back_end_RepostesSAE.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Back_end_RepostesSAE.Migrations;

[DbContext(typeof(ReportsDbContext))]
[Migration("20261120090000_AddCieCaptureRequest")]
public sealed class AddCieCaptureRequest : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE cie_evaluaciones ADD COLUMN IF NOT EXISTS client_request_id uuid;
        CREATE UNIQUE INDEX IF NOT EXISTS ux_cie_eval_request ON cie_evaluaciones(evaluador_id,client_request_id);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP INDEX IF EXISTS ux_cie_eval_request;
        ALTER TABLE cie_evaluaciones DROP COLUMN IF EXISTS client_request_id;
        """);
}
