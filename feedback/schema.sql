-- One private inbox. The secret receipt capability is never stored by the service.
CREATE TABLE IF NOT EXISTS reports (
  proof TEXT PRIMARY KEY NOT NULL,
  id TEXT NOT NULL UNIQUE,
  created INTEGER NOT NULL DEFAULT (unixepoch()),
  report TEXT NOT NULL,
  state TEXT NOT NULL DEFAULT 'received' CHECK (state IN ('received','investigating','need_info','fixed','closed')),
  reply TEXT NOT NULL DEFAULT '' CHECK(length(reply)<=500),
  version TEXT NOT NULL DEFAULT '' CHECK(length(version)<=40),
  issue INTEGER UNIQUE,
  synced INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS by_created ON reports(created);
-- Constant work for the admission limit, including D1's row-read accounting.
CREATE TABLE IF NOT EXISTS intake(stamp INTEGER PRIMARY KEY, total INTEGER NOT NULL);
CREATE TRIGGER IF NOT EXISTS count_intake AFTER INSERT ON reports BEGIN
  INSERT INTO intake(stamp,total) VALUES(unixepoch()/86400,1)
    ON CONFLICT(stamp) DO UPDATE SET total=total+1;
  DELETE FROM intake WHERE stamp < unixepoch()/86400;
END;
-- Bound cleanup work; expired receipts stop resolving at 90 days even in a quiet inbox.
CREATE TRIGGER IF NOT EXISTS prune_after_insert AFTER INSERT ON reports BEGIN
  DELETE FROM reports WHERE proof IN (
    SELECT proof FROM reports WHERE created < unixepoch()-7776000 ORDER BY created LIMIT 8
  );
END;
