\# Booker Development Instructions



This repository contains the Booker appointment booking SaaS.



Public brand: KeyBooker

Production domain: https://www.keybooker.com



\## Authoritative specification



Before making changes, read:



1\. BOOKER\_SPECIFICATION.md

2\. docs/ARCHITECTURE.md

3\. docs/PROGRESS.md

4\. docs/DECISIONS.md



The specification takes precedence over

implementation shortcuts.



\## Critical architecture rules



\- SQL Server only.

\- ADO.NET only.

\- All database access through stored procedures.

\- No inline SQL in application code.

\- Tables prefixed KB\_.

\- Stored procedures prefixed KB\_SP\_.

\- Functions prefixed KB\_FN\_.

\- No Entity Framework persistence.

\- One industry-independent booking engine.

\- Industry-specific configuration through templates.

\- Three subscription tiers.

\- All payments through Stripe.

\- Prepaid SMS credits.

\- English and French localisation.

\- Light, dark and system themes.

\- Strict multi-tenant isolation.



\## Development workflow



1\. Read PROGRESS.md.

2\. Identify the active phase.

3\. Review relevant architecture.

4\. Implement the current phase.

5\. Build.

6\. Test.

7\. Fix failures.

8\. Update documentation.

9\. Commit stable changes.



Do not skip phases.



Do not claim tests passed unless executed.



Do not introduce industry-specific booking logic.



Do not introduce inline SQL.



\## Core architectural test



A new industry must be addable through

configuration without modifying the

underlying booking engine.

