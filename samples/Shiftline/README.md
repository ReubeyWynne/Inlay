# Shiftline

Weekly workforce planning for three fictional industrial sites. Each cell represents one role at one site on one day. Edit required and available headcount to model a change. In a short cell, choose **Move 1** to bring in one spare worker from another site for the same day and role. This uses the saved counts and ignores unsaved edits. Coverage counts up to demand in each cell, so a surplus elsewhere cannot erase an open shift.

## Event streams and board queries

Each Monday identifies one Marten stream. A week without a stream shows a deterministic preview. The first accepted command appends `WeekOpened` with the full roster and the staffing event in one transaction. Replay uses that roster even if the demo generator later changes. A rejected first command leaves no stream.

Wolverine supplies the live `Plan` aggregate through `[WriteModel]`. The pure domain decision checks the revision, slot identity, staffing bounds and transfer eligibility. A transfer can only fill a shortage from matching same-day surplus, preserving headcount. The handlers return `EventsToAppend`. Wolverine and Marten handle the expected stream version and commit.

Marten applies `WeekOpened`, `StaffingAdjusted` and `StaffTransferred` to the inline `WeeklyBoard` projection in the same transaction. The query handler receives this document through `[Entity]`. The board revision counts staffing changes, so it is one less than the stream version. Stale forms and concurrent writes return HTTP 409.

The previous document-only demo stored plans in `mt_doc_plan`. Use a fresh demo database for this version. Existing documents are left untouched and are not imported into streams.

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
```

Run `dotnet inlay verify` to build and exercise the compiled board. The xUnit check renders the page with Hyper template verification and detailed layout errors enabled. After generation, `dotnet build obj/inlay/Verification.slnx -c Release -p:VerifyOnBuild=true` executes the same checks. Building the web project alone excludes test projects.

The colocated `Program.test.cs` integration test requires Docker. Inlay starts the app in memory and Testcontainers provisions a disposable PostgreSQL instance. The test submits rendered forms twice against the same week to exercise concurrent transfers on new and existing streams, reject invalid and stale submissions, and verify persisted staffing counts. No running app or Compose database is required for verification.

## Design notes

- HyperWidgets renders the board and native dialogs. Forms round-trip through the host with Hyper origin checking.
- Inlay owns the colocated Plan.test.cs checks. NuGet.Config resolves Inlay packages from the local feed and other dependencies from NuGet.org.
- The demo assumes all sites are within commuting distance and staff in a role are interchangeable. It tracks counts only. Individual qualifications, travel time and worker assignments are outside the model.

The JasperFx modular monolith examples informed the design. No sample app or employer code was imported.
