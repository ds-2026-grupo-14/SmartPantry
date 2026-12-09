# SmartPantry — Despensa Inteligente y Perfil Nutricional

Aplicación web monolítica en capas construida con **ABP Framework 10.6.0 · .NET 10 · Entity Framework Core 10 · SQL Server · Angular 22** para consultar productos alimenticios desde **Open Food Facts**, configurar preferencias alimentarias y alertas informativas, administrar una despensa personal con control de vencimientos y monitorear la salud de la integración externa desde un panel administrativo.

> **Aviso Ético (`BR-001`):** SmartPantry presenta información pública provista por Open Food Facts (ODbL) y la contrasta con preferencias configuradas por el usuario con carácter estrictamente informativo. No brinda diagnóstico ni consejo médico.

---

## Integrantes (Grupo 14 — UTN FRCU 2026)
- Carricarte Lautaro — `lautarocarricarte46317802-star`
- Susco Santiago — `SantiagoSusco`
- Telli Benjamin — `BenjaTelli`
- Treppo Juan Ignacio — `JuanIgnacioTreppo`

---

## Requisitos Previos
- **.NET 10 SDK** (`10.0.x`) y Visual Studio 2022 / 2026 (o CLI `dotnet`).
- **EF Core CLI (`dotnet-ef`):** `dotnet tool install --global dotnet-ef`
- **Node.js 24 LTS** (24.15.0 o superior) y **Yarn 1.22.x**.
- **SQL Server Developer / Express / LocalDB** y opcionalmente SQL Server Management Studio (SSMS).
- **ABP CLI** (`abp`, opcional para regenerar proxies Angular).

---

## Configuración Local

### 1. Cadena de Conexión a SQL Server
Configurar `ConnectionStrings:Default` en:
- `src/SmartPantry.DbMigrator/appsettings.json`
- `src/SmartPantry.HttpApi.Host/appsettings.json`

Valor por defecto para instancia local:
```json
{
  "ConnectionStrings": {
    "Default": "Server=localhost;Database=SmartPantry;Trusted_Connection=True;TrustServerCertificate=True"
  }
}
```
*(Si se utiliza LocalDB, reemplazar `Server=localhost` por `Server=(localdb)\\MSSQLLocalDB`.)*

### 2. Integración con Open Food Facts y Rate Limiting
En `src/SmartPantry.HttpApi.Host/appsettings.json` se configuran los clientes externos (Product Opener API v3 + Search-a-licious POST) y los límites por usuario autenticado (`Microsoft.AspNetCore.RateLimiting`):

```json
{
  "OpenFoodFacts": {
    "BaseUrl": "https://world.openfoodfacts.org/",
    "SearchBaseUrl": "https://search.openfoodfacts.org/",
    "UserAgent": "SmartPantry/1.0 (ds-2026-grupo-14; ignacio.treppo@gmail.com)",
    "TimeoutSeconds": 35
  },
  "RateLimiting": {
    "ExternalCatalog": {
      "BarcodePermitLimit": 30,
      "TextSearchPermitLimit": 10,
      "WindowSeconds": 60
    }
  }
}
```
- Los secretos productivos (por ejemplo certificados o contraseñas fuera de desarrollo) se administran fuera del repositorio (variables de entorno / `User Secrets`).
- Para probar el límite `HTTP 429 Too Many Requests` localmente sin editar archivos, se puede sobrescribir por variable de entorno antes de levantar el host:
  ```powershell
  $env:RateLimiting__ExternalCatalog__BarcodePermitLimit = "2"
  dotnet run --project ./src/SmartPantry.HttpApi.Host
  ```

---

## Puesta en Marcha (Paso a Paso)

1. **Restaurar y compilar el backend (desde la raíz del repositorio):**
   ```powershell
   dotnet restore ./SmartPantry.slnx
   dotnet build ./SmartPantry.slnx --configuration Release --no-restore
   ```
2. **Aplicar todas las migraciones EF Core y datos semilla en SQL Server:**
   ```powershell
   cd src/SmartPantry.DbMigrator
   dotnet run
   ```
   *(Crea el esquema completo de ABP + `AppProducts`, `AppPantryItems`, `AppPantryItemWarnings`, `AppUserDietaryPreferences`, `AppExternalApiCallLogs` y siembra roles, permisos y usuarios de prueba.)*
3. **Iniciar el Backend API + OpenIddict + Worker de vencimientos (`https://localhost:44359`):**
   ```powershell
   dotnet run --project ./src/SmartPantry.HttpApi.Host
   ```
4. **Instalar dependencias e iniciar el Frontend Angular (`http://localhost:4200`):**
   ```powershell
   cd angular
   yarn install --frozen-lockfile
   yarn start
   ```

### URLs Locales y Usuarios de Prueba
- **Frontend Angular:** `http://localhost:4200`
- **Backend API y Swagger:** `https://localhost:44359/swagger`
- **Administrador (`admin`):** usuario `admin` / contraseña por defecto de ABP (`1q2w3E*`), posee todos los permisos administrativos incluido `SmartPantry.IntegrationMetrics`.
- **Usuario estándar (sin rol `admin`):** usuario `user` / contraseña `1q2w3E*` (sembrado por `TestUserDataSeedContributor`, sin acceso a administración ni a `/admin/integration-metrics`).

### Cómo Detener los Procesos
- **Backend (`HttpApi.Host`):** `Ctrl + C` en la consola donde se ejecutó `dotnet run` (o *Stop Debugging* / `Shift + F5` en Visual Studio).
- **Frontend (`Angular`):** `Ctrl + C` en la consola donde se ejecutó `yarn start`.

---

## Módulos y Recorridos Funcionales Implementados

| Módulo / Ruta Angular | Requerimientos / HUs | Descripción |
|---|---|---|
| **Autenticación y Cuenta** (`/account/*`) | `RF-01`, `RF-02`, `RF-04` | Login/Logout OIDC PKCE (OpenIddict), gestión de perfil propio y administración de usuarios/roles (`@abp/ng.identity`). |
| **Catálogo de Productos** (`/catalog`) | `RF-05`..`RF-09`, `HU-02`, `HU-03` | Búsqueda por código de barras (Product Opener v3) y búsqueda paginada por texto (Search-a-licious POST), ficha nutricional completa (Nutri-Score, NOVA, imagen, ingredientes, alérgenos), manejo explícito de datos faltantes (`"No especificado"`), alerta alimentaria `<app-dietary-alert>`, guardado interno idempotente (sin duplicar códigos de barras), alta manual de productos caseros y botón directo *"Agregar a mi despensa"* (`/pantry?addProductId=<id>`). |
| **Preferencias Alimentarias** (`/preferences`) | `RF-03`, `RF-12`, `HU-01`, `HU-04` | Gestión de términos/alérgenos vigilados con normalización de tildes/mayúsculas, switch de alertas en pantalla, motor `DietaryWarningManager` (`Warning` / `Unverifiable` ante datos incompletos / `Compatible`) y recálculo automático de advertencias de despensa. |
| **Mi Despensa** (`/pantry`) | `RF-10`, `RF-11`, `RF-13`, `RF-14`, `RF-15`, `HU-03`, `HU-04`, `HU-06` | Alta de ítems desde catálogo interno (o preseleccionados desde `/catalog`), filtrado y ordenamiento, edición de cantidad/unidad/vencimiento/notas privadas (máx. 500 chars), registro de consumo preservando historial (`BR-006`), eliminación física con confirmación, aislamiento estricto por usuario (`403 Forbidden` ante terceros) y worker periódico idempotente `ExpirationWarningWorker`. |
| **Métricas de Integración** (`/admin/integration-metrics`) | `HU-05`, `BR-005`, `RNF Seguridad/Observabilidad` | Telemetría transaccional (`RequiresNew`) con `Stopwatch` en `BarcodeLookup` y `TextSearch` sin guardar tokens ni payloads JSON, endpoint protegido con permiso `SmartPantry.IntegrationMetrics`, Rate Limiting por usuario (`429`), y tablero Angular exclusivo para administradores con 6 tarjetas KPI, filtros temporales y desglose por operación. |

---

## Pruebas Automatizadas y Cobertura de Código ($\ge 70\%$)

### 1. Backend (.NET 10 — Sin dependencia de Internet)
```powershell
dotnet restore ./SmartPantry.slnx
dotnet build ./SmartPantry.slnx --configuration Release --no-restore
dotnet test ./SmartPantry.slnx --configuration Release --no-build
```
Incluye pruebas unitarias de dominio (`SmartPantry.Domain.Tests`), pruebas de aplicación con mocks `NSubstitute` (`SmartPantry.Application.Tests`) y pruebas de integración reales sobre EF Core SQLite (`SmartPantry.EntityFrameworkCore.Tests`), cubriendo los 4 casos obligatorios de integración (`RF-08`, `RF-10`/`RF-11`/`RF-14`, `RF-12` y `RF-15`).

### 2. Medición Oficial de Cobertura Unitaria (`CodeCoverage.runsettings`)
El archivo [`CodeCoverage.runsettings`](./CodeCoverage.runsettings) incluye exclusivamente los ensamblados propios `SmartPantry.Domain.dll` y `SmartPantry.Application.dll` (`IncludeTestAssembly=False`) y excluye DTOs, migraciones, código generado, mappers, módulos de configuración, seeders y el wrapper temporal del worker. La medición unitaria ejecuta únicamente los proyectos de pruebas unitarias (`SmartPantry.Domain.Tests` y `SmartPantry.Application.Tests`, excluyendo las pruebas de integración EF Core SQLite):

```powershell
if (Test-Path ./TestResults) { Remove-Item -Recurse -Force ./TestResults }
dotnet test ./test/SmartPantry.Domain.Tests/SmartPantry.Domain.Tests.csproj --configuration Release --no-build --settings CodeCoverage.runsettings --collect:"Code Coverage;Format=Cobertura" --results-directory ./TestResults
dotnet test ./test/SmartPantry.Application.Tests/SmartPantry.Application.Tests.csproj --configuration Release --no-build --settings CodeCoverage.runsettings --collect:"Code Coverage;Format=Cobertura" --results-directory ./TestResults
```
Los reportes XML quedan en `TestResults/<guid>/*.cobertura.xml` y, al consolidarlos sin duplicar ensamblados, se verifica `100 * lines-covered / lines-valid >= 70.0%` (cobertura unitaria verificada: **78,86%** — `1037 / 1315` líneas ejecutables; ramas: **71,63%** — `500 / 698`).

### 3. Frontend (Angular 22 — Vitest + Build de Producción)
```powershell
cd angular
yarn test --watch=false
yarn build
```
*(Para regenerar los proxies de ABP tras cambios de contratos backend, con `HttpApi.Host` corriendo: `cd angular && abp generate-proxy -t ng`.)*

---

## Documentación Técnica de Referencia
Toda la arquitectura, modelo de datos, reglas de negocio (`BR-001`..`BR-010`), contratos API, seguridad y diagrama de clases UML 2.5 se encuentran en la carpeta `docs/`:
- [`docs/00_overview_and_domain.md`](./docs/00_overview_and_domain.md)
- [`docs/01_architecture_and_tech_stack.md`](./docs/01_architecture_and_tech_stack.md)
- [`docs/02_data_models_and_schemas.md`](./docs/02_data_models_and_schemas.md)
- [`docs/03_business_rules_and_workflows.md`](./docs/03_business_rules_and_workflows.md)
- [`docs/04_api_contracts_and_integrations.md`](./docs/04_api_contracts_and_integrations.md)
- [`docs/05_coding_standards_and_patterns.md`](./docs/05_coding_standards_and_patterns.md)
- [`docs/06_security_and_auth.md`](./docs/06_security_and_auth.md)
- [`docs/07_design_class_diagram.md`](./docs/07_design_class_diagram.md)
