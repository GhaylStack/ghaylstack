DO $gs_model$
BEGIN
    IF pg_catalog.pg_is_in_recovery() THEN
        RAISE EXCEPTION 'Model verification requires the writable primary';
    END IF;
END;
$gs_model$;
