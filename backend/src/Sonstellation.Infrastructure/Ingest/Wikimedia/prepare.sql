-- Stage "prepare" of the Wikimedia pipeline (ADR 0014): a fresh wm_stage schema; the snapshot rows are then written by the pipeline.
DROP SCHEMA IF EXISTS wm_stage CASCADE;
CREATE SCHEMA wm_stage;
CREATE UNLOGGED TABLE wm_stage.influence (subject_qid text NOT NULL, object_qid text NOT NULL, referenced boolean NOT NULL);
CREATE UNLOGGED TABLE wm_stage.summary (qid text NOT NULL, lang text NOT NULL, title text NOT NULL, revision_id text NOT NULL,
                                        extract text NOT NULL, url text NOT NULL, retrieved_at timestamptz NOT NULL);
