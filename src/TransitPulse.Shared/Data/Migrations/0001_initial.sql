-- Static data (replaced by every Importer run)
create table stops (
    stop_id        text primary key,
    name           text not null,
    lat            double precision not null,
    lon            double precision not null,
    parent_station text,
    mode           text not null check (mode in ('train', 'tram', 'bus'))
);
create index stops_mode_lat_lon on stops (mode, lat, lon);

create table lines (
    route_id text primary key,
    name     text not null
);

create table line_stations (
    route_id   text not null references lines on delete cascade,
    seq        int  not null,
    station_id text not null,
    primary key (route_id, seq)
);

create table trips (
    trip_id    text primary key,
    route_id   text not null,
    service_id text not null,
    headsign   text not null default ''
);

create table stop_times (
    trip_id    text not null,
    stop_seq   int  not null,
    station_id text not null,
    arrival    text not null, -- GTFS time, may exceed 24:00:00
    primary key (trip_id, stop_seq)
);
create index stop_times_station on stop_times (station_id);

create table calendar (
    service_id text primary key,
    days       boolean[] not null, -- Monday..Sunday
    start_date date not null,
    end_date   date not null
);

create table calendar_dates (
    service_id     text not null,
    date           date not null,
    exception_type smallint not null, -- 1 = added, 2 = removed
    primary key (service_id, date)
);

create table stop_routes (
    stop_id    text not null,
    route_id   text not null,
    route_name text not null,
    mode       text not null check (mode in ('tram', 'bus')),
    primary key (stop_id, route_id)
);

-- Live data (written by the Worker)
create table observations (
    service_date  date not null,
    trip_id       text not null,
    stop_id       text not null,
    route_id      text not null,
    delay_seconds int  not null,
    observed_at   timestamptz not null,
    unique (service_date, trip_id, stop_id)
);
create index observations_route_date on observations (route_id, service_date);

create table snapshot (
    id           int primary key check (id = 1),
    json         jsonb not null,
    generated_at timestamptz not null
);

create table worker_status (
    id            int primary key check (id = 1),
    last_success  timestamptz,
    last_error    text,
    last_error_at timestamptz
);
