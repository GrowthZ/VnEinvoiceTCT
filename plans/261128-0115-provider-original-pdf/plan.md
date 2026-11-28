# Plan: PDF gốc từ nhà cung cấp hóa đơn (INV-05)

Research: ../reports/research-261128-0105-provider-original-invoice-retrieval.md

## Scope
1. Lookup data: read MSTTCGP + TTKhac (XML) / msttcgp + *ttkhac (portal JSON); map provider; pick lookup code.
2. Provider registry (verified 28/11/2026): Viettel, M-Invoice, VNPT, MISA. URL, allowed hosts, code fields, autofill, PDF response hints.
3. WebView2 lookup window: queue of invoices, autofill (+auto submit when no user CAPTCHA), capture PDF from network response / download, %PDF check, save `<...>_NCC.pdf` + `.source.json`, auto-advance; fallback to external browser + clipboard when WebView2 runtime missing.
4. UI: "Tải hóa đơn cổng Thuế" + "Hóa đơn điện tử": NCC column, "PDF gốc NCC", "Gắn PDF gốc…", "Xem PDF gốc".
5. Tests: reader, registry, capture filter, store; UI smoke. Live check with real M-Invoice invoices (auto) and fill check for Viettel/VNPT via screenshots.
6. Docs + changelog.

## Out of scope
Solving provider CAPTCHAs automatically; calling provider APIs without their CAPTCHA; email import (later).
