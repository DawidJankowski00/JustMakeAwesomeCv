# Portal fixtures

Synthetic offer pages that reproduce the structure of each portal (JSON-LD `JobPosting`, the markup the
adapters read, surrounding blocks they must ignore). All companies, people and offer texts are made up.

When a portal changes its layout, save a real offer page from your own browser, keep only the structure,
replace every name, company and text with made-up values, and update the adapter's `SELECTORS`.

LinkedIn fixtures follow ADR-0011: they contain hiring-team and poster blocks with made-up names so the
tests can assert that no personal data of other people is read.
