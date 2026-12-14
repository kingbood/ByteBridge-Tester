PRAGMA journal_mode=WAL;
PRAGMA busy_timeout=3000;
CREATE TABLE IF NOT EXISTS jobs (
 id TEXT PRIMARY KEY, listing TEXT NOT NULL, kind TEXT NOT NULL, seconds INTEGER NOT NULL,
 created INTEGER NOT NULL, expires INTEGER NOT NULL, ticket_hash TEXT UNIQUE,
 claimed INTEGER, public_key TEXT, challenge TEXT, received INTEGER,
 payload TEXT, proof TEXT, receipt TEXT, seal TEXT
);
CREATE INDEX IF NOT EXISTS jobs_listing ON jobs(listing,created);
CREATE TABLE IF NOT EXISTS events (
 id INTEGER PRIMARY KEY, job TEXT NOT NULL, at INTEGER NOT NULL, event TEXT NOT NULL
);
