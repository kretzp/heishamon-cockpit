"""Make a consistent, non-destructive command journal snapshot."""
import argparse
import os
from pathlib import Path
import sqlite3
from contextlib import closing


def archive(source: Path, destination: Path) -> None:
    with closing(sqlite3.connect(source.resolve().as_uri() + "?mode=ro", uri=True)) as db:
        db.execute("SELECT Sequence, CommandId, Payload FROM CommandAudit LIMIT 0")
        db.execute("SELECT Id, Payload FROM Commands LIMIT 0")
        fd = os.open(destination, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
        os.close(fd)
        try:
            with closing(sqlite3.connect(destination)) as output:
                db.backup(output)
                if output.execute("PRAGMA integrity_check").fetchall() != [("ok",)]:
                    raise ValueError("Invalid snapshot")
        except BaseException:
            destination.unlink(missing_ok=True)
            raise


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("destination", type=Path)
    args = parser.parse_args()
    archive(args.source, args.destination)
