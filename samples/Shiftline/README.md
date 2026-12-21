# Shiftline

Weekly workforce planning for three fictional industrial sites. Each cell represents one role at one site on one day. Edit required and available headcount to model a change. Coverage counts up to demand in each cell, so a surplus elsewhere cannot erase an open shift.

## Local development

Use the .NET SDK from global.json and Docker Compose. From the Inlay root run `bash build.sh` to populate the local package feed. Then run the following commands from `samples/Shiftline`.

```sh
export NUGET_PACKAGES="$PWD/../../.cache"
docker compose up -d
dotnet tool restore
dotnet run --project Shiftline.csproj
```

Open http://localhost:5098. Use the Development launch profile for Wolverine runtime compilation. Override ConnectionStrings__Plans for another PostgreSQL instance. The Compose credentials are for local use only. This demo has no authentication or tenant isolation.

```sh
dotnet inlay verify
python3 tests/smoke.py
```

Run `dotnet inlay verify` to build and exercise the compiled board. The xUnit check renders the page with Hyper template verification and detailed layout errors enabled. After generation, `dotnet build obj/inlay/Verification.slnx -c Release -p:VerifyOnBuild=true` executes the same checks. Building the web project alone excludes test projects.

The Python check needs the running app and a disposable database. It edits the week of 3 February 2031 and restores the staffing value, advancing its revision.

## Design notes

- HyperWidgets renders the board and native dialogs. Forms round-trip through the host with Hyper origin checking.
- Wolverine dispatches EditSlot. Marten stores one document per week. A week starts from repeatable sample data until the first edit. Revision checks reject stale forms and optimistic concurrency protects overlapping writes.
- Inlay owns the colocated Plan.test.cs checks. NuGet.Config resolves Inlay packages from the local feed and other dependencies from NuGet.org.
- Site names and roles are fixed demo inputs. Before accepting changes to the role list, replace array positions in form submissions with stable identifiers. There is no worker assignment, approval workflow or historical audit log yet.

The JasperFx modular monolith examples informed the design. No sample app or employer code was imported.
