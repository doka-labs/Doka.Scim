"""The style sheet of the conformance reports, for light and dark displays.

Why Python: the pages are self-contained, so report_page.py and reason_page.py write the rules into each of them.
"""

STYLE = """
:root{color-scheme:light dark;--bg:#f6f7f9;--surface:#fff;--raised:#f1f3f5;--text:#191919;--muted:#5c6066;
--line:#dfe2e6;--link:#0b57b0;--good:#0aac23;--good-text:#006c10;--open:#fbb315;--open-text:#7d5200;
--skip:#a9afb7;--bad:#dc3c3d;--bad-solid:#b3201f;--bad-text:#b3201f}
@media (prefers-color-scheme:dark){:root{--bg:#212529;--surface:#191c1f;--raised:#262b30;--text:#efefef;
--muted:#a5abb2;--line:#373d43;--link:#7ab7ff;--good:#0aac23;--good-text:#53c556;--open:#fbb315;--open-text:#fbc75a;
--skip:#6b737b;--bad:#dc3c3d;--bad-solid:#b3201f;--bad-text:#ff8f8d}}
*{box-sizing:border-box}
body{font:1rem/1.5 system-ui,-apple-system,Segoe UI,sans-serif;margin:0 auto;padding:2rem 1.5rem 4rem;max-width:80rem;
color:var(--text);background:var(--bg)}
h1{font-size:1.9rem;line-height:1.2;margin:0 0 .5rem}h2{font-size:1.3rem;margin:2.5rem 0 .5rem}
h3{font-size:1.05rem;margin:1.75rem 0 .4rem}p{margin:.4rem 0 .8rem;max-width:72ch}a{color:var(--link)}
code{font-size:.875em;overflow-wrap:anywhere}
.note{color:var(--muted);font-size:.9rem}.none{color:var(--muted)}
.table{overflow-x:auto;border:1px solid var(--line);border-radius:10px;background:var(--surface)}
table{border-collapse:collapse;width:100%;font-size:.875rem}
th,td{border-bottom:1px solid var(--line);padding:.5rem .75rem;text-align:left;vertical-align:top;
overflow-wrap:anywhere}
tbody tr:last-child>*{border-bottom:0}th{background:var(--raised);overflow-wrap:normal}
.PASS{color:var(--good-text)}.FAIL,.ERROR{color:var(--bad-text);font-weight:600}.WARN{color:var(--open-text)}
.SKIP{color:var(--muted)}td.PASS,td.FAIL,td.ERROR,td.WARN,td.SKIP{white-space:nowrap}
.banner{border:2px solid var(--bad);border-radius:10px;padding:.6rem .9rem;color:var(--bad-text);font-weight:600;
max-width:none}
.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(16rem,1fr));gap:1rem;margin:1.5rem 0}
.card{border:1px solid var(--line);border-radius:12px;padding:1rem 1.15rem;background:var(--surface)}
.card h3{margin:0;font-size:.95rem;font-weight:600}
.figure{font-size:2.25rem;font-weight:650;line-height:1.15;margin:.35rem 0 .1rem}
.figure small{font-size:.95rem;font-weight:400;color:var(--muted)}
.bar{display:flex;gap:2px;height:8px;margin:.6rem 0 .5rem}
.bar i{display:block;min-width:4px;border-radius:2px}
.bar i:first-child{border-radius:4px 2px 2px 4px}.bar i:last-child{border-radius:2px 4px 4px 2px}
.bar i:only-child{border-radius:4px}
.bar .good{background:var(--good)}.bar .open{background:var(--open)}.bar .skip{background:var(--skip)}
.legend{display:flex;flex-wrap:wrap;gap:.15rem .9rem;font-size:.85rem;color:var(--muted)}
.legend span::before{font-weight:700;margin-right:.3rem}.legend .good::before{content:"\\2713";color:var(--good-text)}
.legend .open::before{content:"\\2715";color:var(--open-text)}.legend .skip::before{content:"\\2013"}
details{border:1px solid var(--line);border-radius:12px;margin:.6rem 0;background:var(--surface)}
summary{cursor:pointer;padding:.8rem 1.1rem;list-style:none;display:grid;
grid-template-columns:1rem minmax(0,1fr) minmax(12rem,21rem);gap:.2rem .75rem;align-items:center}
summary::-webkit-details-marker{display:none}
summary::before{content:"\\203a";font-size:1.4rem;line-height:1;color:var(--muted);transition:transform .15s}
details[open]>summary::before{transform:rotate(90deg)}
summary b{display:block}summary .bar{margin:0 0 .35rem}summary:hover{background:var(--raised);border-radius:12px}
.body{border-top:1px solid var(--line);padding:.8rem 1.1rem 1rem 2.85rem}.body h4{margin:1rem 0 .3rem;font-size:.95rem}
.body h4:first-child{margin-top:0}
.checks{list-style:none;padding:0;margin:0;font-size:.9rem}
.checks li{padding:.2rem 0 .2rem 1.5rem;overflow-wrap:anywhere;position:relative}
.checks li::before{position:absolute;left:0;font-weight:700}
.checks .good::before{content:"\\2713";color:var(--good-text)}
.checks .open::before{content:"\\2715";color:var(--open-text)}.checks .skip::before{content:"\\2013";color:var(--muted)}
.checks em{display:block;font-style:normal;color:var(--muted)}
.filters{display:flex;gap:1rem;flex-wrap:wrap;align-items:center;margin:.8rem 0;font-size:.9rem}
select,input{font:inherit;color:var(--text);background:var(--surface);border:1px solid var(--line);border-radius:6px;
padding:.25rem .5rem}
blockquote{margin:.6rem 0;padding:.1rem 0 .1rem .9rem;border-left:3px solid var(--line);color:var(--muted);
max-width:80ch}
.status{border:1px solid var(--line);border-left:4px solid var(--good);border-radius:8px;background:var(--surface);
padding:.7rem 1rem;max-width:none}.status.missing{border-left-color:var(--bad)}
.tag{display:inline-block;border:1px solid var(--line);border-radius:999px;padding:0 .55rem;font-size:.78rem;
font-weight:600;color:var(--muted);white-space:nowrap}
.tag.explained{color:var(--good-text);border-color:currentColor}.tag.missing{color:#fff;background:var(--bad-solid);
border-color:var(--bad-solid)}
.card .note{margin:.4rem 0 0}
.note.explained::before{content:"\\2713";color:var(--good-text);font-weight:700;margin-right:.3rem}
.note.missing{color:var(--bad-text);font-weight:600}
.reason{border:1px solid var(--line);border-radius:12px;background:var(--surface);padding:.9rem 1.1rem;margin:.6rem 0;
scroll-margin-top:1rem}.reason:target{outline:2px solid var(--link)}.reason h3{margin:0 0 .3rem}
.reason p{max-width:90ch;margin:.2rem 0 .5rem}
.covered{border:0;margin:0;background:none}.covered summary{display:inline-flex;gap:.5rem;padding:.1rem .4rem .1rem 0}
.covered .checks{padding:.4rem 0 0 1.4rem}
@media (max-width:44rem){summary{grid-template-columns:1rem 1fr}summary .result{grid-column:2}}
"""
