#!/usr/bin/env bash
# WP0 helper: creates the solution and projects with `dotnet new` so every .csproj is valid by construction.
# It creates structure only; contracts (enums, ports, DTOs) are written by the orchestrator afterwards.
set -euo pipefail
cd "$(dirname "$0")/.."

command -v dotnet >/dev/null || { echo "dotnet SDK not found. Run scripts/doctor.sh" >&2; exit 1; }
if [ -e Dispatch.sln ] || [ -e Dispatch.slnx ]; then
  echo "Already bootstrapped (solution exists). Nothing to do."; exit 0
fi

export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

cat > Directory.Build.props <<'EOF'
<Project>
  <PropertyGroup>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <LangVersion>latest</LangVersion>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <InvariantGlobalization>true</InvariantGlobalization>
  </PropertyGroup>
</Project>
EOF

# Newer SDKs create .slnx by default; classic .sln is easier to read, but either works.
dotnet new sln -n Dispatch --format sln >/dev/null 2>&1 || dotnet new sln -n Dispatch >/dev/null

new_proj() { # template name path
  dotnet new "$1" -n "$2" -o "$3" >/dev/null
  rm -f "$3/Class1.cs" "$3/UnitTest1.cs"
  dotnet sln add "$3/$2.csproj" >/dev/null
}

new_proj classlib Dispatch.Domain         src/Dispatch.Domain
new_proj classlib Dispatch.Application    src/Dispatch.Application
new_proj classlib Dispatch.Infrastructure src/Dispatch.Infrastructure
new_proj web      Dispatch.Api            src/Dispatch.Api
new_proj console  Dispatch.Simulator      tools/Dispatch.Simulator
new_proj xunit    Dispatch.Domain.Tests        tests/Dispatch.Domain.Tests
new_proj xunit    Dispatch.Application.Tests   tests/Dispatch.Application.Tests
new_proj xunit    Dispatch.Integration.Tests   tests/Dispatch.Integration.Tests

# Layering (dependencies point inward)
dotnet add src/Dispatch.Application    reference src/Dispatch.Domain >/dev/null
dotnet add src/Dispatch.Infrastructure reference src/Dispatch.Application src/Dispatch.Domain >/dev/null
dotnet add src/Dispatch.Api            reference src/Dispatch.Application src/Dispatch.Infrastructure src/Dispatch.Domain >/dev/null
dotnet add tests/Dispatch.Domain.Tests        reference src/Dispatch.Domain >/dev/null
dotnet add tests/Dispatch.Application.Tests   reference src/Dispatch.Application src/Dispatch.Domain >/dev/null
dotnet add tests/Dispatch.Integration.Tests   reference src/Dispatch.Api src/Dispatch.Infrastructure src/Dispatch.Application src/Dispatch.Domain >/dev/null

# Packages declared once here; workers must not add any (see AGENTS.md section 9)
dotnet add src/Dispatch.Infrastructure package Npgsql >/dev/null
dotnet add src/Dispatch.Infrastructure package Dapper >/dev/null
dotnet add tools/Dispatch.Simulator    package Npgsql >/dev/null
dotnet add tests/Dispatch.Integration.Tests package Npgsql >/dev/null
dotnet add tests/Dispatch.Integration.Tests package Dapper >/dev/null
dotnet add tests/Dispatch.Integration.Tests package Testcontainers.PostgreSql >/dev/null
dotnet add tests/Dispatch.Integration.Tests package Microsoft.AspNetCore.Mvc.Testing --version "10.0.15" >/dev/null  # 11.x targets net11 only

# Embed db/migrations/*.sql into Infrastructure (picked up automatically as a project-level targets file)
cat > src/Dispatch.Infrastructure/Directory.Build.targets <<'EOF'
<Project>
  <ItemGroup>
    <EmbeddedResource Include="../../db/migrations/*.sql" LogicalName="%(Filename)%(Extension)" />
  </ItemGroup>
</Project>
EOF

# Placeholders so every owned folder exists and is tracked
for d in src/Dispatch.Infrastructure/Postgres src/Dispatch.Infrastructure/Realtime src/Dispatch.Infrastructure/Telephony \
         tests/Dispatch.Integration.Tests/Persistence tests/Dispatch.Integration.Tests/Api \
         tests/Dispatch.Integration.Tests/Scenarios tests/Dispatch.Integration.Tests/Concurrency \
         tests/Dispatch.Application.Tests/Support docs/diagrams; do
  mkdir -p "$d"; touch "$d/.gitkeep"
done

# Dashboard (Vite + React + TypeScript)
if command -v npm >/dev/null 2>&1 && [ ! -d web ]; then
  npm create vite@latest web -- --template react-ts >/dev/null 2>&1 || echo "WARN: could not scaffold web/ (run: npm create vite@latest web -- --template react-ts)"
  [ -d web ] && npm --prefix web install >/dev/null 2>&1 || true
fi

dotnet restore >/dev/null
dotnet build -warnaserror --nologo -v q
echo "Bootstrap complete. Next: write the WP0 contracts (see docs/work-packages/WP0-foundation.md)."
