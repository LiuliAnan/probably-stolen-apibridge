"""Host-owned durable task records. Never installed in or loaded by the game DLL."""
from __future__ import annotations

import json
import os
from pathlib import Path
import re
import sqlite3
import threading


class TaskJournal:
    """One host owns the journal until close or process exit (including crashes).

    SQLite FULL commits place intent on disk before a game request is published.
    The separate OS lease prevents a second host from restoring the same tasks.
    Unknown schemas and damaged records fail closed; they are never overwritten.
    """
    def __init__(self, directory):
        self.directory = Path(directory).resolve()
        self.directory.mkdir(parents=True, exist_ok=True)
        self.lock = threading.RLock()
        self.connection = None
        self.last_encoded = {}
        self.lease = (self.directory / 'owner.lock').open('a+b')
        try:
            self.lease.seek(0, os.SEEK_END)
            if not self.lease.tell():
                self.lease.write(b'\0')
                self.lease.flush()
            self.lease.seek(0)
            if os.name == 'nt':
                import msvcrt
                msvcrt.locking(self.lease.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl
                fcntl.flock(self.lease, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError as exc:
            self.lease.close()
            raise RuntimeError('task_journal_already_owned') from exc
        try:
            database = self.directory / 'tasks.sqlite3'
            existed = database.exists()
            self.connection = sqlite3.connect(database, check_same_thread=False)
            self.connection.execute('PRAGMA synchronous=FULL')
            version = self.connection.execute('PRAGMA user_version').fetchone()[0]
            if not existed:
                with self.connection:
                    self.connection.execute('CREATE TABLE tasks (task_id TEXT PRIMARY KEY, record TEXT NOT NULL)')
                    self.connection.execute('PRAGMA user_version=1')
            elif version != 1:
                raise ValueError('unsupported_task_journal_schema_preserve_original')
            if self.connection.execute('PRAGMA quick_check').fetchone()[0] != 'ok':
                raise ValueError('damaged_task_journal_preserve_original')
        except BaseException:
            self.close()
            raise

    def save(self, record):
        task_id = record['task_id']
        if not isinstance(task_id, str) or not re.fullmatch('[a-f0-9]{32}', task_id):
            raise ValueError('invalid_task_id')
        encoded = json.dumps(record, ensure_ascii=False, allow_nan=False, separators=(',', ':'))
        with self.lock:
            if self.last_encoded.get(task_id) == encoded:
                return
            with self.connection:
                self.connection.execute('INSERT INTO tasks VALUES (?, ?) ON CONFLICT(task_id) DO UPDATE SET record=excluded.record',
                                        (task_id, encoded))
            self.last_encoded[task_id] = encoded

    def records(self):
        with self.lock:
            rows = self.connection.execute('SELECT task_id, record FROM tasks ORDER BY task_id').fetchall()
        records = []
        for task_id, encoded in rows:
            record = json.loads(encoded)
            if not isinstance(record, dict) or record.get('task_id') != task_id:
                raise ValueError('damaged_task_record_preserve_original')
            records.append(record)
        return records

    def close(self):
        with self.lock:
            if self.connection is not None:
                self.connection.close()
                self.connection = None
            if not self.lease.closed:
                # Closing the descriptor releases the kernel lease after a crash too.
                self.lease.close()

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.close()
