# `.locproj` SQLite Database Schema & Query Architecture

> **Navigation:** [Project README](../README.md) · [Architecture & HITL](architecture.md) · [Binary Formats & Contracts](binary-formats-and-contracts.md) · [User & CLI Guide](user-and-cli-guide.md)

> **Database Engine:** SQLite `3.45+` via `Microsoft.Data.Sqlite` (`.NET 9`)
> **Project File Extension:** `.locproj` (Self-contained portable SQLite database)

---

## 1. Operational Configuration & Integrity Invariants

1. **Single Source of Truth:** Every `.locproj` file stores all imported branches, relational context entities/edges, HITL states, AI candidates, glossary rules, translation memory, asset checklists, and immutable audit logs in one portable file. Binary plugins (`.esp`/`.esm`/`.pex`) are never mutated in place.
2. **Database PRAGMAs (Applied on Connection Open):**
   * `PRAGMA journal_mode = WAL;` (concurrent UI reads during background AI/QA batches)
   * `PRAGMA synchronous = NORMAL;`
   * `PRAGMA foreign_keys = ON;`
   * `PRAGMA busy_timeout = 5000;`
   * `PRAGMA temp_store = MEMORY;`
3. **Immutability Enforcement at the Storage Layer:**
   * `revision_log` blocks `UPDATE` and `DELETE` via SQLite `BEFORE` triggers.
   * `translation_units` enforces an application-actor guard (`session_actor_context` table) via `BEFORE UPDATE` trigger: any write to `target_text` or `hitl_state` when `OLD.hitl_state IN ('APPROVED', 'LOCKED')` fails with `ABORT` unless the active transaction declares an authorized human or upstream-diff actor.

---

## 2. Entity-Relationship Overview

```mermaid
erDiagram
    project_meta ||--o{ project_branches : "has branches"
    project_branches ||--o{ source_containers : "imports"
    project_branches ||--o{ context_entities : "indexes"
    project_branches ||--o{ context_edges : "links"
    project_branches ||--o{ translation_units : "contains"
    source_containers ||--o{ translation_units : "owns"
    translation_units ||--o{ ai_candidates : "receives"
    ai_batch_jobs ||--o{ ai_candidates : "produces"
    translation_units ||--o{ revision_log : "audits"
    project_meta ||--o{ glossary_terms : "enforces"
    project_meta ||--o{ translation_memory : "stores"
    project_branches ||--o{ asset_localization_tasks : "tracks"
```

---

## 3. Complete Declarative SQLite DDL (`.locproj` v1)

```sql
PRAGMA foreign_keys = ON;

-- ---------------------------------------------------------------------------
-- 1. Project Metadata & Session Actor Context
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS project_meta (
    project_id          TEXT PRIMARY KEY,
    name                TEXT NOT NULL,
    game_id             TEXT NOT NULL DEFAULT 'skyrimse'
                        CHECK (game_id IN ('skyrimse', 'skyrimle', 'fallout4', 'starfield')),
    source_locale       TEXT NOT NULL DEFAULT 'en',
    target_locale       TEXT NOT NULL DEFAULT 'es',
    default_encoding    TEXT NOT NULL DEFAULT 'utf8',
    schema_version      INTEGER NOT NULL DEFAULT 1,
    created_at_utc      TEXT NOT NULL,
    updated_at_utc      TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS session_actor_context (
    singleton_id        INTEGER PRIMARY KEY CHECK (singleton_id = 1),
    actor_kind          TEXT NOT NULL DEFAULT 'HUMAN'
                        CHECK (actor_kind IN ('HUMAN', 'PLUGIN_PAIR_HARVEST', 'TM_PREFILL', 'UPSTREAM_DIFF', 'AI_CANDIDATE_ACCEPT', 'QA_BATCH_FIX', 'AI_GATEWAY')),
    actor_label         TEXT NOT NULL DEFAULT 'local-user',
    allow_protected_edit INTEGER NOT NULL DEFAULT 0 CHECK (allow_protected_edit IN (0, 1))
);

INSERT OR IGNORE INTO session_actor_context (singleton_id, actor_kind, actor_label, allow_protected_edit)
VALUES (1, 'HUMAN', 'local-user', 1);

-- ---------------------------------------------------------------------------
-- 2. Branches & Imported Source Containers (e.g., v1.x Stable + v2.x Remake)
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS project_branches (
    branch_id           INTEGER PRIMARY KEY AUTOINCREMENT,
    project_id          TEXT NOT NULL REFERENCES project_meta(project_id) ON DELETE CASCADE,
    branch_slug         TEXT NOT NULL UNIQUE,
    display_name        TEXT NOT NULL,
    upstream_version    TEXT NOT NULL,
    is_primary          INTEGER NOT NULL DEFAULT 0 CHECK (is_primary IN (0, 1)),
    created_at_utc      TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS source_containers (
    container_id        INTEGER PRIMARY KEY AUTOINCREMENT,
    branch_id           INTEGER NOT NULL REFERENCES project_branches(branch_id) ON DELETE CASCADE,
    relative_path       TEXT NOT NULL,
    container_kind      TEXT NOT NULL
                        CHECK (container_kind IN ('ESP', 'ESM', 'ESL', 'STRINGS', 'PEX', 'SKYUI_TXT', 'MCM_JSON', 'ASSET_DDS', 'ASSET_PNG')),
    byte_size           INTEGER NOT NULL,
    sha256_hex          TEXT NOT NULL,
    tes4_flags          INTEGER,
    masters_json        TEXT NOT NULL DEFAULT '[]',
    imported_at_utc     TEXT NOT NULL,
    UNIQUE (branch_id, relative_path)
);

-- ---------------------------------------------------------------------------
-- 3. Relational Context Graph (Normalized FormKeys)
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS context_entities (
    entity_id           INTEGER PRIMARY KEY AUTOINCREMENT,
    branch_id           INTEGER NOT NULL REFERENCES project_branches(branch_id) ON DELETE CASCADE,
    form_key            TEXT NOT NULL,
    entity_kind         TEXT NOT NULL
                        CHECK (entity_kind IN ('NPC', 'VTYP', 'RACE', 'QUST', 'DIAL', 'INFO', 'MGEF', 'SPEL', 'BOOK', 'PEX_OBJECT')),
    edid                TEXT NOT NULL DEFAULT '',
    display_name        TEXT NOT NULL DEFAULT '',
    metadata_json       TEXT NOT NULL DEFAULT '{}',
    UNIQUE (branch_id, form_key, entity_kind)
);

CREATE INDEX IF NOT EXISTS idx_context_entities_lookup
    ON context_entities (branch_id, entity_kind, form_key);

CREATE TABLE IF NOT EXISTS context_edges (
    edge_id             INTEGER PRIMARY KEY AUTOINCREMENT,
    branch_id           INTEGER NOT NULL REFERENCES project_branches(branch_id) ON DELETE CASCADE,
    from_form_key       TEXT NOT NULL,
    to_form_key         TEXT NOT NULL,
    edge_kind           TEXT NOT NULL
                        CHECK (edge_kind IN ('SPEAKER', 'VOICE_TYPE', 'RACE', 'OWNING_QUEST', 'TOPIC_PARENT', 'TOPIC_LINK_TO', 'SHARED_INFO', 'MAGIC_EFFECT', 'QUEST_ALIAS')),
    ordinal             INTEGER NOT NULL DEFAULT 0
);

CREATE INDEX IF NOT EXISTS idx_context_edges_from
    ON context_edges (branch_id, from_form_key, edge_kind);

CREATE INDEX IF NOT EXISTS idx_context_edges_to
    ON context_edges (branch_id, to_form_key, edge_kind);

-- ---------------------------------------------------------------------------
-- 4. Translation Units (Core Segment Table)
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS translation_units (
    unit_id             INTEGER PRIMARY KEY AUTOINCREMENT,
    branch_id           INTEGER NOT NULL REFERENCES project_branches(branch_id) ON DELETE CASCADE,
    container_id        INTEGER NOT NULL REFERENCES source_containers(container_id) ON DELETE CASCADE,
    stable_unit_key     TEXT NOT NULL,
    form_key            TEXT NOT NULL,
    record_sig          TEXT NOT NULL,
    edid                TEXT NOT NULL DEFAULT '',
    subrecord_sig       TEXT NOT NULL,
    subrecord_index     INTEGER NOT NULL DEFAULT 0,
    string_table_kind   TEXT NOT NULL DEFAULT 'NONE'
                        CHECK (string_table_kind IN ('NONE', 'STRINGS', 'DLSTRINGS', 'ILSTRINGS', 'VMAD', 'PEX', 'KEY_VALUE')),
    external_string_id  INTEGER,
    pex_string_index    INTEGER,
    pex_safety_tier     TEXT NOT NULL DEFAULT 'NA'
                        CHECK (pex_safety_tier IN ('NA', 'TIER_1_UI_SAFE', 'TIER_2_REVIEW_GATED', 'TIER_3_STRUCTURAL_LOCKED')),
    source_text         TEXT NOT NULL,
    source_hash_sha256  TEXT NOT NULL,
    target_text         TEXT NOT NULL DEFAULT '',
    hitl_state          TEXT NOT NULL DEFAULT 'UNTRANSLATED'
                        CHECK (hitl_state IN ('UNTRANSLATED', 'MT_SUGGESTED', 'NEEDS_REVIEW', 'HUMAN_EDITED', 'APPROVED', 'LOCKED')),
    upstream_diff_status TEXT NOT NULL DEFAULT 'BASE'
                        CHECK (upstream_diff_status IN ('BASE', 'UNCHANGED', 'SOURCE_MODIFIED', 'ADDED', 'REMOVED')),
    previous_source_text TEXT,
    qa_severity         TEXT NOT NULL DEFAULT 'OK'
                        CHECK (qa_severity IN ('OK', 'INFO', 'WARN', 'ERROR')),
    qa_flags_mask       INTEGER NOT NULL DEFAULT 0,
    qa_report_json      TEXT NOT NULL DEFAULT '[]',
    speaker_form_key    TEXT,
    quest_form_key      TEXT,
    dial_form_key       TEXT,
    fuz_duration_ms     INTEGER,
    reviewer_comment    TEXT NOT NULL DEFAULT '',
    updated_at_utc      TEXT NOT NULL,
    UNIQUE (branch_id, stable_unit_key)
);

CREATE INDEX IF NOT EXISTS idx_tu_branch_state
    ON translation_units (branch_id, hitl_state, qa_severity);

CREATE INDEX IF NOT EXISTS idx_tu_branch_formkey
    ON translation_units (branch_id, form_key, record_sig);

CREATE INDEX IF NOT EXISTS idx_tu_branch_context_batch
    ON translation_units (branch_id, quest_form_key, dial_form_key, unit_id);

CREATE INDEX IF NOT EXISTS idx_tu_source_hash
    ON translation_units (source_hash_sha256);

-- Full-Text Search (FTS5 External Content)
CREATE VIRTUAL TABLE IF NOT EXISTS translation_units_fts USING fts5(
    source_text,
    target_text,
    edid,
    reviewer_comment,
    content='translation_units',
    content_rowid='unit_id',
    tokenize='unicode61 remove_diacritics 1'
);

CREATE TRIGGER IF NOT EXISTS trg_tu_fts_insert AFTER INSERT ON translation_units BEGIN
    INSERT INTO translation_units_fts(rowid, source_text, target_text, edid, reviewer_comment)
    VALUES (new.unit_id, new.source_text, new.target_text, new.edid, new.reviewer_comment);
END;

CREATE TRIGGER IF NOT EXISTS trg_tu_fts_delete AFTER DELETE ON translation_units BEGIN
    INSERT INTO translation_units_fts(translation_units_fts, rowid, source_text, target_text, edid, reviewer_comment)
    VALUES ('delete', old.unit_id, old.source_text, old.target_text, old.edid, old.reviewer_comment);
END;

CREATE TRIGGER IF NOT EXISTS trg_tu_fts_update AFTER UPDATE OF source_text, target_text, edid, reviewer_comment ON translation_units BEGIN
    INSERT INTO translation_units_fts(translation_units_fts, rowid, source_text, target_text, edid, reviewer_comment)
    VALUES ('delete', old.unit_id, old.source_text, old.target_text, old.edid, old.reviewer_comment);
    INSERT INTO translation_units_fts(rowid, source_text, target_text, edid, reviewer_comment)
    VALUES (new.unit_id, new.source_text, new.target_text, new.edid, new.reviewer_comment);
END;

-- Immutability Guard: Block AI/non-human overwrites of APPROVED or LOCKED units
CREATE TRIGGER IF NOT EXISTS trg_tu_protect_approved_locked
BEFORE UPDATE OF target_text, hitl_state ON translation_units
WHEN OLD.hitl_state IN ('APPROVED', 'LOCKED')
 AND (
     (SELECT actor_kind FROM session_actor_context WHERE singleton_id = 1) = 'AI_GATEWAY'
     OR (SELECT allow_protected_edit FROM session_actor_context WHERE singleton_id = 1) = 0
 )
BEGIN
    SELECT RAISE(ABORT, 'HITL_GUARD: Cannot mutate APPROVED or LOCKED translation unit without explicit human/diff privilege.');
END;

-- ---------------------------------------------------------------------------
-- 5. Translation Memory & Offline Trigram Fuzzy Index
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS translation_memory (
    tm_id               INTEGER PRIMARY KEY AUTOINCREMENT,
    project_id          TEXT NOT NULL REFERENCES project_meta(project_id) ON DELETE CASCADE,
    source_locale       TEXT NOT NULL,
    target_locale       TEXT NOT NULL,
    source_text         TEXT NOT NULL,
    source_norm_hash    TEXT NOT NULL,
    context_sig         TEXT NOT NULL DEFAULT '*',
    target_text         TEXT NOT NULL,
    provenance          TEXT NOT NULL
                        CHECK (provenance IN ('HUMAN_APPROVED', 'PLUGIN_PAIR_HARVEST', 'TMX_IMPORT', 'BUNDLE_IMPORT')),
    origin_branch_slug  TEXT NOT NULL DEFAULT '',
    usage_count         INTEGER NOT NULL DEFAULT 1,
    updated_at_utc      TEXT NOT NULL,
    UNIQUE (project_id, source_locale, target_locale, source_norm_hash, context_sig)
);

CREATE VIRTUAL TABLE IF NOT EXISTS tm_trigram_fts USING fts5(
    source_text,
    content='translation_memory',
    content_rowid='tm_id',
    tokenize='trigram'
);

CREATE TRIGGER IF NOT EXISTS trg_tm_fts_insert AFTER INSERT ON translation_memory BEGIN
    INSERT INTO tm_trigram_fts(rowid, source_text) VALUES (new.tm_id, new.source_text);
END;

CREATE TRIGGER IF NOT EXISTS trg_tm_fts_delete AFTER DELETE ON translation_memory BEGIN
    INSERT INTO tm_trigram_fts(tm_trigram_fts, rowid, source_text) VALUES ('delete', old.tm_id, old.source_text);
END;

CREATE TRIGGER IF NOT EXISTS trg_tm_fts_update AFTER UPDATE OF source_text ON translation_memory BEGIN
    INSERT INTO tm_trigram_fts(tm_trigram_fts, rowid, source_text) VALUES ('delete', old.tm_id, old.source_text);
    INSERT INTO tm_trigram_fts(rowid, source_text) VALUES (new.tm_id, new.source_text);
END;

-- ---------------------------------------------------------------------------
-- 6. AI Batch Queue & Isolated Candidates Table
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS ai_batch_jobs (
    job_id              TEXT PRIMARY KEY,
    branch_id           INTEGER NOT NULL REFERENCES project_branches(branch_id) ON DELETE CASCADE,
    provider_kind       TEXT NOT NULL
                        CHECK (provider_kind IN ('LM_STUDIO', 'OLLAMA', 'GEMINI', 'OPENAI_COMPAT', 'CLI_AGENT', 'MCP_CLIENT', 'MCP_SERVER')),
    model_id            TEXT NOT NULL,
    prompt_template_ver TEXT NOT NULL,
    total_units         INTEGER NOT NULL,
    completed_units     INTEGER NOT NULL DEFAULT 0,
    estimated_input_tok INTEGER NOT NULL DEFAULT 0,
    actual_input_tok    INTEGER NOT NULL DEFAULT 0,
    actual_output_tok   INTEGER NOT NULL DEFAULT 0,
    status              TEXT NOT NULL DEFAULT 'QUEUED'
                        CHECK (status IN ('QUEUED', 'RUNNING', 'PAUSED', 'COMPLETED', 'FAILED', 'CANCELLED')),
    error_message       TEXT,
    created_at_utc      TEXT NOT NULL,
    updated_at_utc      TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS ai_candidates (
    candidate_id        INTEGER PRIMARY KEY AUTOINCREMENT,
    unit_id             INTEGER NOT NULL REFERENCES translation_units(unit_id) ON DELETE CASCADE,
    job_id              TEXT NOT NULL REFERENCES ai_batch_jobs(job_id) ON DELETE CASCADE,
    provider_kind       TEXT NOT NULL,
    model_id            TEXT NOT NULL,
    candidate_text      TEXT NOT NULL,
    rationale_note      TEXT NOT NULL DEFAULT '',
    token_input         INTEGER NOT NULL DEFAULT 0,
    token_output        INTEGER NOT NULL DEFAULT 0,
    qa_passed           INTEGER NOT NULL DEFAULT 0 CHECK (qa_passed IN (0, 1)),
    qa_issues_json      TEXT NOT NULL DEFAULT '[]',
    status              TEXT NOT NULL DEFAULT 'PENDING_REVIEW'
                        CHECK (status IN ('PENDING_REVIEW', 'ACCEPTED', 'REJECTED', 'SUPERSEDED')),
    created_at_utc      TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_ai_candidates_unit_status
    ON ai_candidates (unit_id, status, created_at_utc DESC);

-- ---------------------------------------------------------------------------
-- 7. Glossary & Terminology Enforcement
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS glossary_terms (
    term_id             INTEGER PRIMARY KEY AUTOINCREMENT,
    project_id          TEXT NOT NULL REFERENCES project_meta(project_id) ON DELETE CASCADE,
    source_term         TEXT NOT NULL,
    target_term         TEXT NOT NULL,
    match_mode          TEXT NOT NULL DEFAULT 'CASE_INSENSITIVE'
                        CHECK (match_mode IN ('CASE_INSENSITIVE', 'EXACT', 'INFLECTED')),
    term_kind           TEXT NOT NULL DEFAULT 'PREFERRED'
                        CHECK (term_kind IN ('PREFERRED', 'DO_NOT_TRANSLATE', 'FORBIDDEN')),
    gender_hint         TEXT NOT NULL DEFAULT 'ANY'
                        CHECK (gender_hint IN ('ANY', 'MASC', 'FEM', 'NEUTRAL')),
    domain_scope        TEXT NOT NULL DEFAULT 'GLOBAL',
    notes               TEXT NOT NULL DEFAULT '',
    UNIQUE (project_id, source_term, term_kind, domain_scope)
);

-- ---------------------------------------------------------------------------
-- 8. Immutable Append-Only Revision Log
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS revision_log (
    rev_id              INTEGER PRIMARY KEY AUTOINCREMENT,
    unit_id             INTEGER NOT NULL REFERENCES translation_units(unit_id) ON DELETE CASCADE,
    actor_kind          TEXT NOT NULL
                        CHECK (actor_kind IN ('HUMAN', 'PLUGIN_PAIR_HARVEST', 'TM_PREFILL', 'UPSTREAM_DIFF', 'AI_CANDIDATE_ACCEPT', 'QA_BATCH_FIX')),
    actor_label         TEXT NOT NULL,
    prev_state          TEXT NOT NULL,
    new_state           TEXT NOT NULL,
    prev_target_text    TEXT NOT NULL,
    new_target_text     TEXT NOT NULL,
    reason              TEXT NOT NULL DEFAULT '',
    created_at_utc      TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_revision_log_unit
    ON revision_log (unit_id, rev_id DESC);

CREATE TRIGGER IF NOT EXISTS trg_revision_log_no_update
BEFORE UPDATE ON revision_log BEGIN
    SELECT RAISE(ABORT, 'AUDIT_IMMUTABLE: revision_log rows cannot be updated.');
END;

CREATE TRIGGER IF NOT EXISTS trg_revision_log_no_delete
BEFORE DELETE ON revision_log BEGIN
    SELECT RAISE(ABORT, 'AUDIT_IMMUTABLE: revision_log rows cannot be deleted.');
END;

-- ---------------------------------------------------------------------------
-- 9. Rasterized Asset Localization Checklist (.DDS Posters / Book PNGs)
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS asset_localization_tasks (
    asset_task_id       INTEGER PRIMARY KEY AUTOINCREMENT,
    branch_id           INTEGER NOT NULL REFERENCES project_branches(branch_id) ON DELETE CASCADE,
    relative_asset_path TEXT NOT NULL,
    asset_kind          TEXT NOT NULL
                        CHECK (asset_kind IN ('DDS_TEXTURE', 'PNG_BOOK_PAGE', 'BIK_VIDEO_SUB')),
    source_sha256       TEXT NOT NULL,
    transcribed_source_text TEXT NOT NULL DEFAULT '',
    approved_target_text TEXT NOT NULL DEFAULT '',
    qa_status           TEXT NOT NULL DEFAULT 'PENDING_TRANSCRIPTION'
                        CHECK (qa_status IN ('PENDING_TRANSCRIPTION', 'TEXT_APPROVED', 'RENDERED', 'QA_PASSED', 'QA_FAILED')),
    localized_file_path TEXT,
    localized_sha256    TEXT,
    fomod_group_key     TEXT NOT NULL DEFAULT 'Optional_Assets',
    notes               TEXT NOT NULL DEFAULT '',
    UNIQUE (branch_id, relative_asset_path)
);
```

---

## 4. Hot-Path Query Specifications

1. **100k-Row Virtualized Grid Paging:** Queries `idx_tu_branch_state` (`WHERE branch_id = ? AND hitl_state IN (...)`) or joins `translation_units_fts` when search text is active, returning compact row DTOs in `< 8 ms`.
2. **Context-Grouped AI Batching:** Uses `idx_tu_branch_context_batch` (`ORDER BY quest_form_key, dial_form_key, unit_id`) so dialogue lines under the same `DIAL` topic and `QUST` quest arrive in conversation order.
3. **Offline Fuzzy TM Lookup:** Queries `tm_trigram_fts MATCH ?` for top `25` lexical candidates, then ranks exact normalized Levenshtein similarity in `.NET 9`.
4. **Cross-Branch Propagation:** Joins `translation_units` across two `branch_id`s on `stable_unit_key` AND `source_hash_sha256` equality to copy `APPROVED`/`LOCKED`/`HUMAN_EDITED` translations safely.
