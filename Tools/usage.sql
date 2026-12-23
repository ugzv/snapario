-- The D1 database snapario-counts, filled by functions/count.js. It holds totals only: nothing
-- here says that two days' counts came from the same copy.
-- Apply: npx wrangler d1 execute snapario-counts --remote --file Tools/usage.sql
CREATE TABLE IF NOT EXISTS counts (
  day TEXT NOT NULL,                   -- in UTC
  platform TEXT NOT NULL,              -- mac or windows
  version TEXT NOT NULL,
  system TEXT NOT NULL,                -- of macOS or Windows
  chip TEXT NOT NULL,                  -- arm64 or x64
  country TEXT NOT NULL,
  age TEXT NOT NULL,                   -- since its first count: new, under a week, month or quarter, older
  copies INTEGER NOT NULL,             -- in use that day
  week INTEGER NOT NULL,               -- of those, on their first day that week, from Monday
  month INTEGER NOT NULL,              -- of those, on their first day that month
  PRIMARY KEY (day, platform, version, system, chip, country, age)
) WITHOUT ROWID;
