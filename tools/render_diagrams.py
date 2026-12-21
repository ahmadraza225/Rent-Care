"""
Renders the Mermaid diagram sources in RentCare_Documentation/Diagrams/Source to PNG (and SVG) with headless Chromium.
Usage: python tools/render_diagrams.py      (needs: pip install playwright; internet access for the Mermaid script)
"""
from pathlib import Path
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "RentCare_Documentation" / "Diagrams" / "Source"
DEST = {
    "01": "Architecture", "02": "Architecture", "08": "Architecture",
    "04": "Database",
    "05": "Workflows", "09": "Workflows",
    "03": "UML", "06": "UML", "07": "UML",
}
MERMAID = "https://cdn.jsdelivr.net/npm/mermaid@11/dist/mermaid.min.js"
THEME = {
    "fontFamily": "Segoe UI, Arial, sans-serif", "fontSize": "15px",
    "primaryColor": "#f9dcdf", "primaryBorderColor": "#d1305f", "primaryTextColor": "#243a66",
    "lineColor": "#881144", "secondaryColor": "#fdf0f3", "tertiaryColor": "#fff7f9",
    "clusterBkg": "#fff7f9", "clusterBorder": "#ec8499",
    "actorBkg": "#f9dcdf", "actorBorder": "#d1305f", "actorTextColor": "#243a66",
    "signalColor": "#881144", "signalTextColor": "#243a66", "labelBoxBkgColor": "#f9dcdf",
    "noteBkgColor": "#fdf0f3", "noteBorderColor": "#ec8499",
}

HTML = """<!doctype html><html><head><meta charset="utf-8"><style>body{margin:0;background:#fff}#c{padding:24px;display:inline-block}</style></head>
<body><div id="c"><pre class="mermaid"></pre></div></body></html>"""


def main():
    with sync_playwright() as p:
        browser = p.chromium.launch()
        page = browser.new_page(viewport={"width": 1800, "height": 1200}, device_scale_factor=2)
        page.set_content(HTML)
        page.add_script_tag(url=MERMAID)
        for src in sorted(SRC.glob("*.mmd")):
            out_dir = ROOT / "RentCare_Documentation" / "Diagrams" / DEST.get(src.name[:2], "Architecture")
            out_dir.mkdir(parents=True, exist_ok=True)
            code = src.read_text(encoding="utf-8")
            svg = page.evaluate("""async ([code, theme, id]) => {
                mermaid.initialize({ startOnLoad: false, theme: 'base', themeVariables: theme, securityLevel: 'loose',
                                     flowchart: { htmlLabels: true, curve: 'basis' }, er: { layoutDirection: 'TB' } });
                const { svg } = await mermaid.render(id, code);
                document.querySelector('#c').innerHTML = svg;
                return svg;
            }""", [code, THEME, "d" + src.stem.replace("-", "")])
            (out_dir / f"{src.stem}.svg").write_text(svg, encoding="utf-8")
            page.locator("#c").screenshot(path=str(out_dir / f"{src.stem}.png"))
            print("rendered", out_dir.name, src.stem)
        browser.close()


if __name__ == "__main__":
    main()
