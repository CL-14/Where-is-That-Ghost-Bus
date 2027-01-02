# Where Is That Ghost Bus?

A C# / .NET 10 web application that tracks Irish public buses in real time and measures how often a
scheduled bus is predicted but never actually appears (a "ghost bus").

It uses the National Transport Authority's (NTA) open GTFS (static timetable) and GTFS-Realtime
(live) feeds, which cover bus operators across Ireland (Dublin Bus, Go-Ahead Ireland, Bus Éireann and others).

Final-year project, BSc Computing, Dorset College Dublin.

---

## Contents

- [Where Is That Ghost Bus?](#where-is-that-ghost-bus)
  - [Contents](#contents)
  - [Features](#features)
  - [How reliability is measured](#how-reliability-is-measured)
  - [Architecture](#architecture)
  - [Tech stack](#tech-stack)
  - [Prerequisites](#prerequisites)
  - [Getting the data](#getting-the-data)
  - [Configuration](#configuration)
  - [Build, run and test locally](#build-run-and-test-locally)
  - [Trying the web app without an API key](#trying-the-web-app-without-an-api-key)
  - [Deployment (Docker)](#deployment-docker)
    - [Public access (Cloudflare Tunnel + Access)](#public-access-cloudflare-tunnel--access)
  - [Operations scripts](#operations-scripts)
  - [Database](#database)
  - [Known limitations](#known-limitations)
  - [Data sources and attribution](#data-sources-and-attribution)

---

## Features

| Page | What it does |
| --- | --- |
| **Home** (`/`) | Summary cards: buses tracked right now, current alerts, links to every section. |
| **Stops** (`/stops`) | Search all stops by name. |
| **Stop detail** (`/stop/{code}`) | Buses currently within a chosen radius of a stop, nearest first, with route names. |
| **Live map** (`/map`) | Every tracked bus on an OpenStreetMap map (Leaflet), refreshed every minute; click a bus for its route and position age. |
| **Reliability** (`/reliability`) | Per-day and per-route figures: trips predicted, cancelled, never seen and "silent", for complete days only. |
| **Alerts** (`/alerts`) | Current NTA service alerts with route names, severity, validity times (Irish time) and a text filter. |
| **Data-age banner** (every page) | Minutes since the collector's last successful poll; turns into a warning after 10 minutes. |
| **Contribute** (`/Account/Register`, `/Account/Login`) | Optional accounts, only for people who want to contribute. Every page above works without one. |
| **My reports** (`/reports`) | Contributors report a bus that never came (route, stop number, day, time due, notes), and view, edit and delete their own reports, with the admin's note on each decision. Route and stop are checked against the timetable; reports go back at most 14 days. |
| **Change password** (`/Account/ChangePassword`) | Any logged-in account, for example to replace a temporary password from the admin. |
| **Admin** (`/admin`, `/admin/users`, `/admin/reports`) | Admin role only: approve or reject reports with an optional note to the contributor; list, create, change role, deactivate and reactivate accounts, and set a temporary password. |

**Accounts** use ASP.NET Core Identity with two roles, `Admin` and `Contributor`, checked on the server.
The admin account comes from `ADMIN_EMAIL` at start-up. Sessions end after 30 minutes without activity.
The design and its reasons are in [docs/identity-design.md](docs/identity-design.md).

Behind the website, a collector service polls the NTA feeds 24/7 and stores what it sees in SQLite. The
data it builds up over weeks is what the reliability figures are calculated from.

## How reliability is measured

For each service day, the collector records every bus trip that the TripUpdates feed predicts, and every trip
that a real vehicle reports in the Vehicles feed.

- **Never seen**: a predicted trip that no vehicle ever reported.
- **Cancelled**: a predicted trip the NTA marked as `CANCELED`.
- **Silent**: never seen and not cancelled. These are the candidate "ghost buses".

Rules that keep the figures honest:

- Only complete days are counted: days with at least 500 successful polls of each feed. A day when the
  collector was down would otherwise look like a day full of ghost buses.
- Only buses are counted (route type 3 in `routes.txt`); the feeds also contain rail and Luas.
- Routes with 80% or more silent trips over the period are labelled "probably not tracked" and left out of the
  figures: their buses most likely send no positions at all. They are listed separately on the page.
- Days whose silent share is at least 1.5 times the median day are marked "unusual": such a jump is more likely
  a gap in vehicle tracking than real ghost buses. They are marked, not removed.
- These are estimates: a silent trip may be a bus that ran without sending its position. See
  [Known limitations](#known-limitations).

The figures are compared with the NTA's own published reliability figures (the "lost kilometre rate") in
[docs/validation.md](docs/validation.md). In short, the silent share is roughly twice the official rate,
which suggests that many silent trips are tracking gaps rather than buses that did not run.

The calculation lives in `TfiBus.Core/ReliabilityCalculator.cs` and `CollectorReader.GetRouteDayReliability`,
and is covered by unit tests.

## Architecture

```mermaid
flowchart LR
    NTA["NTA GTFS-Realtime API<br/>(Vehicles, TripUpdates, Alerts)"]
    GTFS["Static GTFS files<br/>(stops.txt, routes.txt)"]

    subgraph Server["Home server (Docker Compose)"]
        Collector["TfiBus.Collector<br/>background worker<br/>1 request / 61 s per API key"]
        DB[("SQLite<br/>collector.db<br/>(WAL mode)")]
        Web["TfiBus.Web<br/>Blazor Server<br/>port 5080"]
        Tunnel["cloudflared<br/>(outbound tunnel)"]
    end

    CF["Cloudflare<br/>HTTPS + Access login<br/>(email one-time PIN,<br/>email allow-list)"]

    HC["Healthchecks.io<br/>(outage email)"]
    Browser["Browser"]
    OSM["OpenStreetMap tiles"]

    NTA -->|protobuf over HTTPS| Collector
    Collector -->|writes| DB
    Collector -.->|heartbeat ping| HC
    DB -->|read-only| Web
    GTFS --> Web
    Tunnel -->|http://web:8080| Web
    Tunnel <-.->|outbound connection| CF
    Browser <-->|HTTPS + SignalR| CF
    OSM --> Browser
```

| Project | Role |
| --- | --- |
| `TfiBus.Core` | Class library with all shared logic: feed client, protobuf-to-record mapping, poll schedule, database writer and read-only reader, reliability calculation, stop/route loading, distance maths. No UI code. |
| `TfiBus.Collector` | Worker service (`BackgroundService`) that polls one feed per minute and writes to SQLite. Pings a health-check URL after successful polls. |
| `TfiBus.Web` | Blazor Server website. Pages only display data; logic is called from `TfiBus.Core`. Opens `collector.db` read-only, and keeps accounts and missed-bus reports in its own `app.db` (ASP.NET Core Identity, EF Core). |
| `TfiBus.Tests` | xUnit tests for Core (mapping, schedule, database, reader, reliability, distance, map data, time zones) and for the website's account and report services (seeding, user management, report validation). |
| `TfiBus.Cli` | Small console tool used early in the project to test the feed and stop lookup by hand. |

Design decisions worth knowing:

- Collector and website are separate processes. The website can be restarted or redeployed without losing a
  minute of data, and a website bug cannot stop collection.
- One request per 61 seconds per API key. The NTA allows one request per minute per key across all feeds
  (confirmed in writing by NTA API Support, December 2026). With one key the collector alternates Vehicles and
  TripUpdates and fetches Alerts every 30th poll. With the optional secondary key the two keys take turns every
  30.5 seconds: the primary key fetches Vehicles every minute, the secondary fetches TripUpdates, with Alerts
  about every 30 minutes (`PollSchedule.cs`). Only one request is in flight at a time.
- SQLite in WAL mode. A single file, easy to back up, and WAL lets the website read while the collector writes.
- Own copy of `gtfs-realtime.proto`. The classes are generated at build time by `Grpc.Tools` with
  `Google.Protobuf`, instead of depending on an unmaintained bindings package.

## Tech stack

- .NET 10 / C#: ASP.NET Core Blazor Server (interactive server rendering), Worker Service
- SQLite via `Microsoft.Data.Sqlite`
- Google.Protobuf + Grpc.Tools for GTFS-Realtime decoding
- CsvHelper for the static GTFS files
- Bootstrap 5 for layout, Leaflet 1.9.4 + OpenStreetMap for the live map
- xUnit for tests
- Docker / Docker Compose for deployment, GitHub Actions for CI

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Git
- For deployment: Docker with the Compose plugin
- Optional: `sqlite3` command-line tool (used by the `ops/` scripts)
- To run the collector: a free NTA API key (see below)

## Getting the data

1. NTA API key (only needed for the collector).
Register at the [NTA developer portal](https://developer.nationaltransport.ie/) and subscribe to the
GTFS-Realtime API. Keep the key out of the repository; it is passed in through the `TFI_API_KEY` environment variable.

2. Static GTFS files.
Download the combined GTFS zip from [Transport for Ireland's open data page](https://www.transportforireland.ie/transitData/Data/GTFS_Realtime.zip)
and unzip it into a folder named `GTFS_Realtime/` at the repository root. The folder is git-ignored because
it is several hundred megabytes. The website only needs `stops.txt` and `routes.txt`.

The NTA publishes a new timetable from time to time. `feed_info.txt` shows the version you have; if live trips
stop matching the schedule, download it again.

## Configuration

All settings come from standard .NET configuration, so each one can be set in `appsettings.json`, as an
environment variable (`:` becomes `__`, e.g. `Collector__DatabasePath`) or on the command line
(`--Collector:DatabasePath=...`). Nothing secret is stored in the repository.

| Setting | Used by | Default | Meaning |
| --- | --- | --- | --- |
| `TFI_API_KEY` | Collector | *(none, required)* | NTA API key. Environment variable or `.env` file only. |
| `TFI_SECONDARY_API_KEY` | Collector | *(none)* | Optional second NTA key; doubles the poll rate. Environment variable or `.env` file only. |
| `HEALTHCHECK_URL` | Collector | *(none)* | Optional Healthchecks.io ping URL; if unset, no pings are sent. |
| `ADMIN_EMAIL` | Web | *(none)* | Account made Admin at start-up (created if missing). Environment variable or `.env` file only. |
| `ADMIN_PASSWORD` | Web | *(none)* | Password used only when the `ADMIN_EMAIL` account has to be created. Environment variable or `.env` file only. |
| `Auth:SessionMinutes` | Web | `30` | Minutes without activity before a login expires (sliding). Set to `1` to demonstrate expiry. |
| `DataProtection:KeysPath` | Web | *(not set)* | Folder where the login-cookie keys are saved, so logins survive restarts. In Docker: `/appdata/keys`. |
| `ConnectionStrings:AppDb` | Web | `Data Source=app.db` | The website's own database (accounts). In Docker: `/appdata/app.db`; the `appdata` folder must exist and belong to user 1000 before the first start. |
| `Collector:DatabasePath` | Collector, Web | `collector.db` | Path to the SQLite database. |
| `Collector:PollIntervalSeconds` | Collector | `61` | Seconds between requests with the same key. Values below 60 are raised to 60 (NTA limit). |
| `Gtfs:StopsPath` | Web | `GTFS_Realtime/stops.txt` | Static stops file. |
| `Gtfs:RoutesPath` | Web | `GTFS_Realtime/routes.txt` | Static routes file. |

> `TfiBus.Web/appsettings.Development.json` contains paths for my machine. On another machine,
> override them on the command line as shown below, or edit that file locally.

## Build, run and test locally

```bash
git clone https://github.com/CL-14/Dotnet_TFI_Project.git
cd Dotnet_TFI_Project

dotnet build TfiBus.slnx       # builds all projects
dotnet test TfiBus.slnx        # runs the xUnit tests
```

**Run the collector** (needs the API key; writes `collector.db` in the current folder):

```bash
export TFI_API_KEY=your-key-here
dotnet run --project TfiBus.Collector
```

**Run the website** from the repository root (in a second terminal), pointing it at the database and GTFS files:

```bash
dotnet run --project TfiBus.Web -- \
  --Collector:DatabasePath="$PWD/collector.db" \
  --Gtfs:StopsPath="$PWD/GTFS_Realtime/stops.txt" \
  --Gtfs:RoutesPath="$PWD/GTFS_Realtime/routes.txt"
```

Then open the URL printed in the terminal (by default `http://localhost:5052`).

## Trying the web app without an API key

The website only reads a database, so it can be run from a copy of a collected database without an API
key or a running collector: run the website command above with `Collector:DatabasePath` pointing at the copy.
The pages will show the data as it was when the copy was taken (the banner will say how old it is).

## Deployment (Docker)

The app is deployed with Docker Compose on a home Linux server. It is reachable from the internet only through a
Cloudflare Tunnel protected by Cloudflare Access (see [Public access](#public-access-cloudflare-tunnel--access)),
so no port is opened on the home router.

```bash
# On the server, in the repository folder:
cp .env.example .env            # then edit .env and fill in the real values
mkdir -p data gtfs appdata     # appdata must exist (owned by you) BEFORE the first start: see below
cp /path/to/GTFS_Realtime/stops.txt /path/to/GTFS_Realtime/routes.txt gtfs/ #if you are trying to run the server, don't forget that your actual path needs to be entered here.

docker compose up -d --build    # builds and starts both services
docker compose ps               # both should be "running"
```

- `collector` (built from `Dockerfile`) writes `./data/collector.db`. It restarts automatically after a crash or reboot.
- `web` (built from `Dockerfile.web`) serves the site on port 5080 and mounts `./data`, `./gtfs` and `./appdata`.
  It runs as user 1000 and keeps its own database (`appdata/app.db`) and cookie keys (`appdata/keys`) in
  `./appdata`. Create that folder yourself first: if Docker creates it, it belongs to root, the website
  cannot write there and it stops at start-up ("SQLite Error 14: unable to open database file").
- `cloudflared` (official Cloudflare image) runs the tunnel. It only starts when the `public` profile is enabled,
  so it is skipped on machines without a tunnel token.
- Logs are capped (10 MB × 3 files per service) so they cannot fill the disk.

### Public access (Cloudflare Tunnel + Access)

The site is published at a private-by-default address on the author's domain:

1. Cloudflare Access (Zero Trust, free plan) has a self-hosted application for the site's hostname with an
   *Allow* policy listing the permitted email addresses, plus an "emails ending in" rule for the college's student email domain. The application's only login method is **One-time PIN**: visitors enter their email and, if it is on the
   list, receive a code by email. Nobody else gets through, and visitors need no account. (Emails not on the list
   are told a code was sent, but none is, so outsiders cannot discover which addresses are allowed.)
   **Gotcha:** since June 2026, new Zero Trust accounts default to the "Cloudflare" login, which only admits
   members of the Cloudflare account. One-time PIN must be added under *Integrations → Identity providers*
   **before** the application is created, then selected as the application's identity provider, with
   *Apply instant authentication* on.
2. A Cloudflare Tunnel has a public hostname pointing to `http://web:8080`, the website's name on the
   Compose network. It must be `http://`, not `https://`: the website speaks plain HTTP inside Docker, and an
   `https://` route fails with a 502 error (`tls: first record does not look like a TLS handshake` in the
   `cloudflared` logs). Visitors still get HTTPS, because Cloudflare encrypts the connection to the browser.
3. On the server, `.env` contains `COMPOSE_PROFILES=public` and `CLOUDFLARE_TUNNEL_TOKEN=<token>`, and
   `docker compose up -d` starts `cloudflared` alongside the other services.

Why this design: `cloudflared` only makes outbound connections, so the server accepts no incoming connections
from the internet, its home IP address is not published, and HTTPS certificates are handled by Cloudflare. The
Access policy is created before the hostname, so the site is never public without the login in front of it.

## Operations scripts

| Script | Run on | What it does |
| --- | --- | --- |
| `ops/check.sh` | server | Container status, minutes since the last successful poll, polls and failures in the last 24 h, recent errors, disk use. |
| `ops/backup.sh` | server (cron) | Safe SQLite `.backup` copy of `collector.db` and `app.db`, integrity check, gzip, keeps the newest 7 of each in `backups/`. |
| `ops/pull-db.sh` | your main machine | Copies a fresh snapshot of the server's database to my laptop for development. This needs my own server environment variables (server details are not stored in the repo, so feel free to personalize it so it works on yours). |

Outages are detected by a dead-man's switch: the collector pings Healthchecks.io after successful polls, and
Healthchecks.io sends an email if the pings stop.

## Database

Two SQLite files. The website's own `app.db` holds the accounts (the standard ASP.NET Core Identity tables)
and the `MissedBusReports` table, both created by EF Core migrations applied at start-up
(`TfiBus.Web/Data/Migrations`; new ones are made with `dotnet ef migrations add <Name>`, the tool version is
pinned in `dotnet-tools.json`, restore it with `dotnet tool restore`); the rest of this section is about the collector's database.

One SQLite file written by the collector. Times are Unix seconds (UTC); service dates are `YYYYMMDD` text, as in GTFS.

| Table | One row per | Purpose |
| --- | --- | --- |
| `trip_predicted` | service date + trip | Every trip seen in TripUpdates: first/last seen, delay, schedule relationship (`Scheduled`, `Canceled`, ...). |
| `trip_observed` | service date + trip | Every trip a real vehicle reported in the Vehicles feed: first/last seen, vehicle id. |
| `poll_log` | poll | Every request: time, feed, success, HTTP status, entity count, error text. Used for the complete-day rule and monitoring. |
| `vehicle_latest` | vehicle | Latest position of every bus, replaced on each Vehicles poll. Used by the map and stop pages. |
| `alert_current` | alert | Alerts from the latest Alerts poll, replaced each time. |

```mermaid
erDiagram
    trip_predicted ||--o| trip_observed : "same start_date + trip_id (LEFT JOIN)"
    trip_predicted {
        TEXT start_date PK
        TEXT trip_id PK
        TEXT route_id
        TEXT schedule_relationship
        INTEGER last_delay_s
    }
    trip_observed {
        TEXT start_date PK
        TEXT trip_id PK
        TEXT route_id
        TEXT vehicle_id
        INTEGER seen_count
    }
    poll_log {
        INTEGER polled_at
        TEXT feed
        INTEGER ok
        INTEGER http_status
    }
    vehicle_latest {
        TEXT vehicle_id PK
        TEXT route_id
        REAL latitude
        REAL longitude
        INTEGER position_time
    }
    alert_current {
        TEXT alert_id PK
        TEXT route_ids
        TEXT severity
        INTEGER active_to
    }
```

A trip is "never seen" when a `trip_predicted` row has no matching `trip_observed` row. Route names come from
the static `routes.txt`, joined in memory by `route_id`.

## Known limitations

- "Silent" is an estimate. A bus that runs without sending GPS positions counts as silent. Some routes are close
  to 100% silent, which almost certainly means they are not tracked rather than not running. A lot of old buses share this issue.
- Short outages are not excluded. The complete-day rule (500 polls per feed) does not catch a one-hour NTA
  outage; the 24 November 2026 outage raised that day's silent figure to 6.3% against about 4% normally.
- Positions update about once a minute with two API keys (about every two minutes with one), so buses on the map
  move in jumps rather than smoothly.
- The poll rate doubled on 18 December 2026, when the secondary key was added. Polling more often can catch a few
  more briefly-tracked trips, so silent figures from before and after are not exactly comparable. The effect is
  small: 99.3% of observed trips were already seen five or more times at the old rate.
- While the site is private, visitors log in twice: Cloudflare Access (an email code), then the app's own login
  if they want to contribute. The Cloudflare step goes away when the site becomes public.
- There is no "forgot password" email. A contributor who forgets their password asks the admin, who sets a
  temporary one (on the account's admin page) and passes it on privately; the contributor then changes it.
- Missed-bus reports are not yet checked against the collected data; the admin approves or rejects them by hand.
- The login-cookie keys in `appdata/keys` are stored unencrypted on Linux, protected only by file permissions
  (Microsoft's default for keys kept on disk outside Windows).

## Data sources and attribution

- Transit data: National Transport Authority (Transport for Ireland) GTFS and GTFS-Realtime, provided "as is".
- Map tiles and map data: © [OpenStreetMap](https://www.openstreetmap.org/copyright) contributors.
- Map library: [Leaflet](https://leafletjs.com/) (BSD-2-Clause), included in `TfiBus.Web/wwwroot/lib/leaflet/`.

---

**Author:** Antonio Cruel · **Supervisor:** John Rowley
