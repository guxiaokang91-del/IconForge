-- IconForge Anonymous Telemetry Schema (Cloudflare D1 / SQLite)

CREATE TABLE IF NOT EXISTS devices (
    uid TEXT PRIMARY KEY,
    first_seen TEXT NOT NULL,
    last_seen TEXT NOT NULL,
    launches INTEGER NOT NULL DEFAULT 1,
    app_version TEXT NOT NULL DEFAULT 'unknown',
    os_version TEXT NOT NULL DEFAULT 'unknown',
    country TEXT NOT NULL DEFAULT 'UN'
);

CREATE TABLE IF NOT EXISTS daily_active (
    day TEXT NOT NULL,
    uid TEXT NOT NULL,
    launches INTEGER NOT NULL DEFAULT 1,
    PRIMARY KEY (day, uid)
);

CREATE INDEX IF NOT EXISTS idx_devices_last_seen ON devices(last_seen);
CREATE INDEX IF NOT EXISTS idx_daily_active_day ON daily_active(day);
