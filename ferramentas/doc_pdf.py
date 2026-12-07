"""Builds Release/JunoControl2Ponte-documentation.pdf from docs/BRIDGE.md.

Minimal Markdown (headings, paragraphs, lists, tables with |, ``` blocks, `code`, **bold**) to HTML, then
headless Chrome prints the PDF. The intermediate HTML stays in build/.
Usage: python3 ferramentas/doc_pdf.py
"""

import html
import os
import re
import subprocess
import sys
import tempfile

RAIZ = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ORIGEM = os.path.join(RAIZ, "docs", "BRIDGE.md")
HTML = os.path.join(RAIZ, "build", "BRIDGE.html")
PDF = os.path.join(RAIZ, "Release", "JunoControl2Ponte-documentation.pdf")
CHROME = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"

CSS = """
@page { size: A4; margin: 16mm 14mm; }
body { font: 9.5pt/1.4 -apple-system, "Helvetica Neue", Arial, sans-serif; color: #111; }
h1 { font-size: 18pt; margin: 0 0 8pt; }
h2 { font-size: 13pt; margin: 16pt 0 6pt; border-bottom: 1px solid #999; padding-bottom: 2pt; }
h3 { font-size: 10.5pt; margin: 12pt 0 4pt; }
p, ul { margin: 4pt 0; }
ul { padding-left: 16pt; }
code { font: 8.5pt Menlo, Consolas, monospace; }
pre { font: 8.5pt/1.35 Menlo, Consolas, monospace; background: #f3f3f3; padding: 6pt; white-space: pre-wrap; }
table { border-collapse: collapse; width: 100%; margin: 4pt 0 8pt; page-break-inside: auto; }
tr { page-break-inside: avoid; }
th, td { border: 1px solid #bbb; padding: 2pt 4pt; text-align: left; vertical-align: top; }
th { background: #e8e8e8; }
"""


def inline(texto):
    partes = re.split(r"(`[^`]+`)", texto)
    saida = []
    for p in partes:
        if p.startswith("`") and p.endswith("`") and len(p) > 1:
            saida.append("<code>" + html.escape(p[1:-1]) + "</code>")
        else:
            t = html.escape(p)
            t = re.sub(r"\*\*(.+?)\*\*", r"<strong>\1</strong>", t)
            saida.append(t)
    return "".join(saida)


def celulas(linha):
    linha = linha.strip().strip("|")
    # "\|" inside a cell is a literal bar
    return [c.strip().replace("\\|", "|") for c in re.split(r"(?<!\\)\|", linha)]


def converter(md):
    linhas = md.split("\n")
    out, i = [], 0
    while i < len(linhas):
        l = linhas[i]
        if l.startswith("```"):
            bloco = []
            i += 1
            while i < len(linhas) and not linhas[i].startswith("```"):
                bloco.append(linhas[i])
                i += 1
            out.append("<pre>" + html.escape("\n".join(bloco)) + "</pre>")
            i += 1
            continue
        m = re.match(r"^(#{1,3}) (.*)", l)
        if m:
            n = len(m.group(1))
            out.append("<h%d>%s</h%d>" % (n, inline(m.group(2)), n))
            i += 1
            continue
        if l.startswith("|") and i + 1 < len(linhas) and re.match(r"^\|[-| ]+\|$", linhas[i + 1].strip()):
            cab = celulas(l)
            out.append("<table><thead><tr>" + "".join("<th>%s</th>" % inline(c) for c in cab) + "</tr></thead><tbody>")
            i += 2
            while i < len(linhas) and linhas[i].startswith("|"):
                out.append("<tr>" + "".join("<td>%s</td>" % inline(c) for c in celulas(linhas[i])) + "</tr>")
                i += 1
            out.append("</tbody></table>")
            continue
        if re.match(r"^(- |\d+\. )", l):
            ordenada = not l.startswith("- ")
            itens = []
            while i < len(linhas) and (re.match(r"^(- |\d+\. )", linhas[i]) or linhas[i].startswith("  ")):
                if linhas[i].startswith("  "):
                    itens[-1] += " " + linhas[i].strip()
                else:
                    itens.append(re.sub(r"^(- |\d+\. )", "", linhas[i]))
                i += 1
            tag = "ol" if ordenada else "ul"
            out.append("<%s>%s</%s>" % (tag, "".join("<li>%s</li>" % inline(x) for x in itens), tag))
            continue
        if not l.strip():
            i += 1
            continue
        par = []
        while i < len(linhas) and linhas[i].strip() and not re.match(r"^(#|\||```|- |\d+\. )", linhas[i]):
            par.append(linhas[i].strip())
            i += 1
        out.append("<p>%s</p>" % inline(" ".join(par)))
    return "\n".join(out)


def main():
    with open(ORIGEM, encoding="utf-8") as f:
        corpo = converter(f.read())
    os.makedirs(os.path.dirname(HTML), exist_ok=True)
    os.makedirs(os.path.dirname(PDF), exist_ok=True)
    with open(HTML, "w", encoding="utf-8") as f:
        f.write('<!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><title>Juno Bridge</title>'
                "<style>%s</style></head><body>%s</body></html>" % (CSS, corpo))
    perfil = tempfile.mkdtemp(prefix="chrome-doc-")
    r = subprocess.run([CHROME, "--headless=new", "--no-pdf-header-footer", "--disable-gpu",
                        "--user-data-dir=" + perfil, "--print-to-pdf=" + PDF, "file://" + HTML],
                       capture_output=True, text=True, timeout=120)
    subprocess.run(["rm", "-rf", perfil])
    if r.returncode != 0 or not os.path.exists(PDF):
        sys.exit("Chrome failed (%d): %s" % (r.returncode, r.stderr[-2000:]))
    print("%s (%d bytes)" % (PDF, os.path.getsize(PDF)))


if __name__ == "__main__":
    main()
