-- Reporting views for Tableau. Run after the API has created the schema:
--   docker compose exec postgres psql -U fintrack -d fintrack -f /reporting/tableau_views.sql
-- Tableau connects with the read-only "tableau_reader" role created below.

CREATE OR REPLACE VIEW rpt_invoice_aging AS
SELECT
    t."Name"                       AS tenant,
    i."InvoiceNumber"              AS invoice_number,
    i."VendorName"                 AS vendor,
    i."Province"                   AS province,
    i."Currency"                   AS currency,
    i."Total"                      AS total,
    i."DueDate"                    AS due_date,
    i."Status"                     AS status,
    CASE
        WHEN i."Status" = 'Paid'                     THEN 'Paid'
        WHEN i."DueDate" >= CURRENT_DATE             THEN 'Current'
        WHEN CURRENT_DATE - i."DueDate" <= 30        THEN '1-30 days'
        WHEN CURRENT_DATE - i."DueDate" <= 60        THEN '31-60 days'
        WHEN CURRENT_DATE - i."DueDate" <= 90        THEN '61-90 days'
        ELSE '90+ days'
    END                            AS aging_bucket
FROM "Invoices" i
JOIN "Tenants" t ON t."Id" = i."TenantId";

CREATE OR REPLACE VIEW rpt_tax_collected_by_province AS
SELECT
    t."Name"                                   AS tenant,
    i."Province"                               AS province,
    date_trunc('month', i."CreatedAt")::date   AS month,
    SUM(i."Gst")                               AS gst,
    SUM(i."Pst")                               AS pst_qst_rst,
    SUM(i."Hst")                               AS hst,
    SUM(i."Total")                             AS gross
FROM "Invoices" i
JOIN "Tenants" t ON t."Id" = i."TenantId"
WHERE i."Status" <> 'Void'
GROUP BY 1, 2, 3;

CREATE OR REPLACE VIEW rpt_reconciliation_rate AS
SELECT
    t."Name"                                         AS tenant,
    date_trunc('week', p."ReceivedOn")::date         AS week,
    COUNT(*)                                         AS payments,
    COUNT(*) FILTER (WHERE p."Status" = 'Matched')   AS auto_or_manual_matched,
    COUNT(*) FILTER (WHERE p."Status" = 'NeedsReview') AS needs_review,
    ROUND(100.0 * COUNT(*) FILTER (WHERE p."Status" = 'Matched') / NULLIF(COUNT(*), 0), 1) AS match_rate_pct
FROM "Payments" p
JOIN "Tenants" t ON t."Id" = p."TenantId"
GROUP BY 1, 2;

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'tableau_reader') THEN
        CREATE ROLE tableau_reader LOGIN PASSWORD 'tableau_reader';
    END IF;
END $$;
GRANT SELECT ON rpt_invoice_aging, rpt_tax_collected_by_province, rpt_reconciliation_rate TO tableau_reader;
