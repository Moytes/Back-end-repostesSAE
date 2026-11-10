# Back-end-RepostesSAE — Microservicio de Reportes y Evaluaciones Clínicas

Microservicio backend (.NET / ASP.NET Core) para canalizaciones, evaluaciones psicopedagógicas, sesiones psicológicas, tamizajes **TEA** y reportes agregados dentro del ecosistema SAE de USEBEQ.

> Este servicio absorbió lo que antes era un microservicio Rust/Axum independiente (`back-end-clinical`). Se consolidó aquí para mantener un solo stack (.NET) en todo el backend.

## Stack

- ASP.NET Core (.NET 10)
- Dapper + Npgsql sobre PostgreSQL (Neon) — acceso a datos por SQL directo, sin ORM de por medio
- Autenticación JWT Bearer (mismo secreto/issuer/audience que `backend-core`)

## Endpoints

| Controlador | Ruta base | Qué hace |
|---|---|---|
| `CanalizacionesController` | `/api/canalizaciones` | Registro y seguimiento de canalizaciones a especialistas |
| `EvaluacionesController` | `/api/clinical/evaluaciones-psicopedagogicas` | Evaluaciones psicopedagógicas completas |
| `SesionesController` | `/api/clinical/alumnos/{id}/sesiones`, `/api/clinical/sesiones/{id}` | Sesiones psicológicas por alumno |
| `TeaController` | `/api/clinical/health`, `/api/clinical/evaluate/tea`, `/api/clinical/history/tea` | Tamizaje TEA (cálculo de puntaje + historial) |
| `ReportesController` | `/api/clinical/reportes` | Reportes agregados (alertas TEA, resumen CIE) para dashboards |
| `EvaluacionesPedagogicasController` | `/api/evaluaciones-pedagogicas` | Fase 3: evaluaciones inicial/posterior por alumno, comparación y resumen de avance (pedagógico, no clínico) |

Todos (excepto `health`) requieren JWT válido; varios además exigen rol `ESPECIALISTA_PSI` y validan que el alumno esté dentro del alcance escolar del usuario (`IScopeRepository`).

## Configuración

`ConnectionStrings:ReportsDb` en `appsettings.Development.json` (o `REPORTS_DB_CONNECTION` por variable de entorno). Corre por defecto en el puerto configurado en `Properties/launchSettings.json`.

## Desarrollo

```bash
dotnet restore
dotnet run
```

Migraciones EF Core (crean/actualizan el esquema, incluyendo tablas TEA/CIE):

```bash
dotnet ef database update
```

## Evaluaciones y avance por alumno (fase 3)

Módulo pedagógico basado en **instrumentos versionados** (`ped_*`, migración `20261110090000_AddEvaluacionesPedagogicas`).
No genera diagnósticos ni usa IA. Reglas y comparación: `Services/EvaluacionPedagogicaReglas.cs` y `Services/AvanceComparador.cs`.

- **Instrumentos**: los define USEBEQ desde la pantalla *Instrumentos de evaluación* del frontend
  (`POST /instrumentos`, `PUT /instrumentos/{id}/estado`, `GET /instrumentos/{id}/historial`). Cada versión nace
  con validación PENDIENTE; marcarla VALIDADO exige la referencia del oficio/acta. Una versión con evaluaciones queda
  congelada: los cambios se publican como versión nueva. Pueden administrarlos los roles de
  `EvaluacionesPedagogicas:RolesGestionInstrumentos` (por defecto `["ADMIN"]`).
  `Scripts/demo-instrumento-avance.sql` crea uno de **demostración** (no puede marcarse como validado).
- **PDF del expediente**: incluye la sección «Avance pedagógico» (conteos por comparación, sin porcentajes, con avisos
  de validación y causalidad). Si la migración no está aplicada, la sección se omite y el PDF sigue funcionando.
- **Permisos** (`EvaluacionesPedagogicas:Perfiles`, por clave de rol del JWT):

  ```json
  "EvaluacionesPedagogicas": {
    "Perfiles": {
      "DOCENTE":      { "Alcance": "GRUPO",        "Registrar": true,  "AnularFinalizadas": false },
      "ESPECIALISTA": { "Alcance": "ESCUELA_AREA", "Registrar": true,  "AnularFinalizadas": true },
      "ADMIN":        { "Alcance": "ESCUELA",      "Registrar": false, "AnularFinalizadas": false }
    },
    "ZonaHoraria": "America/Mexico_City"
  }
  ```

  Sin la sección se usan solo DOCENTE y ESPECIALISTA. La consulta institucional (USEBEQ) se habilita
  configurando el rol que la represente (alcance `ESCUELA` = escuelas asignadas o zona del usuario).
- **Gateway**: requiere la ruta `/api/evaluaciones-pedagogicas/{**catch-all}` → `reportes-cluster`.

### Pruebas

```bash
cd Tests
dotnet test                                   # unitarias (las de integración se omiten)
PED_TEST_PG="Host=127.0.0.1;Port=5432;Username=postgres;Database=postgres" dotnet test   # + integración
```

Las de integración crean y borran una base temporal `ped_test_*`; **nunca** apunte `PED_TEST_PG` a la base real.
