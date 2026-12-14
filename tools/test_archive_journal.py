from contextlib import closing
from pathlib import Path
import sqlite3
import tempfile
import unittest

from archive_journal import archive


class ArchiveTests(unittest.TestCase):
    def test_snapshot_preserves_wal_and_refuses_overwrite(self):
        with tempfile.TemporaryDirectory() as root:
            source, dest = Path(root) / "source.db", Path(root) / "copy.db"
            with closing(sqlite3.connect(source)) as db:
                db.executescript("""
                    PRAGMA journal_mode=WAL;
                    CREATE TABLE Commands(Id,Payload);
                    CREATE TABLE CommandAudit(Sequence,CommandId,Payload);
                    INSERT INTO Commands VALUES(1,'fixture');
                    INSERT INTO CommandAudit VALUES(1,1,'prepared');
                """)
                archive(source, dest)
                with self.assertRaises(FileExistsError):
                    archive(source, dest)
                with closing(sqlite3.connect(dest)) as copy:
                    for table in ("Commands", "CommandAudit"):
                        query = "SELECT * FROM " + table
                        self.assertEqual(db.execute(query).fetchall(), copy.execute(query).fetchall())
