"""Invented documents for the pictures of the Documentos app (used by tools/shots.py)."""
import io, os, zipfile
from PIL import Image, ImageDraw, ImageFont
W = 'xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"'
S = 'xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"'
R = '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">%s</Relationships>'

def make(folder):
    os.makedirs(folder, exist_ok=True); at = lambda n: os.path.join(folder, n)
    open(at('Lista de compras.txt'), 'w', encoding='utf-8').write('Pão\nLeite\nMaçãs\nCafé\n\nLevar os sacos.')
    p = lambda t, s='', b='': '<w:p><w:pPr>%s</w:pPr><w:r><w:rPr>%s</w:rPr><w:t xml:space="preserve">%s</w:t></w:r></w:p>' % ('<w:pStyle w:val="%s"/>' % s if s else '', b, t)
    dot = lambda t: '<w:p><w:pPr><w:numPr><w:ilvl w:val="0"/></w:numPr></w:pPr><w:r><w:t>%s</w:t></w:r></w:p>' % t
    row = lambda *c: '<w:tr>%s</w:tr>' % ''.join('<w:tc>%s</w:tc>' % p(x) for x in c)
    im = Image.new('RGB', (900, 360), '#DCE9F5'); d = ImageDraw.Draw(im)
    for i, h in enumerate((120, 190, 150, 260)): d.rectangle([90 + i * 200, 330 - h, 210 + i * 200, 330], fill='#2B579A')
    pic = io.BytesIO(); im.save(pic, 'PNG')
    body = p('Ata da reunião', 'Heading1') + p('Estiveram presentes todos os moradores. A reunião começou às nove da noite, na entrada do prédio.') + p('Obras no telhado', 'Heading2') + p('Foram vistos dois orçamentos:') + dot('Telhados do Norte, com garantia de dez anos') + dot('Casa Segura, mais barato mas sem garantia') + '<w:tbl>%s%s%s</w:tbl>' % (row('Empresa', 'Preço', 'Prazo'), row('Telhados do Norte', '4 200 €', '3 semanas'), row('Casa Segura', '3 650 €', '5 semanas')) + p('Decisão', 'Heading2') + p('Avança o primeiro orçamento, por unanimidade.', '', '<w:b/>') + '<w:p><w:r><a:blip r:embed="r1"/></w:r></w:p>' + p('A próxima reunião fica marcada para março.')
    with zipfile.ZipFile(at('Ata da reunião.docx'), 'w') as z: z.writestr('word/document.xml', '<w:document %s><w:body>%s</w:body></w:document>' % (W, body)); z.writestr('word/_rels/document.xml.rels', R % '<Relationship Id="r1" Type="t" Target="media/a.png"/>'); z.writestr('word/media/a.png', pic.getvalue())
    rows = [('Mês', 'Renda', 'Luz', 'Água', 'Compras', 'Total')] + [(m, 600, 40 + i * 3.5, 18.2, 310 + i * 12, 968.2 + i * 15.5) for i, m in enumerate('Janeiro Fevereiro Março Abril Maio Junho Julho Agosto Setembro Outubro Novembro Dezembro'.split())]
    cell = lambda v: '<c t="inlineStr"><is><t>%s</t></is></c>' % v if isinstance(v, str) else '<c><v>%s</v></c>' % v
    sheet = lambda rr: '<worksheet %s><sheetData>%s</sheetData></worksheet>' % (S, ''.join('<row>%s</row>' % ''.join(map(cell, r)) for r in rr))
    with zipfile.ZipFile(at('Orçamento da casa.xlsx'), 'w') as z:
        z.writestr('xl/workbook.xml', '<workbook %s><sheets><sheet name="Este ano" r:id="r1"/><sheet name="Resumo" r:id="r2"/></sheets></workbook>' % S); z.writestr('xl/_rels/workbook.xml.rels', R % '<Relationship Id="r1" Type="t" Target="worksheets/s1.xml"/><Relationship Id="r2" Type="t" Target="worksheets/s2.xml"/>'); z.writestr('xl/worksheets/s1.xml', sheet(rows)); z.writestr('xl/worksheets/s2.xml', sheet([('Total do ano', 12641.4)]))
    pages = []; f = lambda s: ImageFont.truetype('C:/Windows/Fonts/segoeui.ttf', s)
    for n in range(3):
        g = Image.new('RGB', (1240, 1754), 'white'); d = ImageDraw.Draw(g); d.text((120, 120), 'Contrato de energia' if n == 0 else 'Condições, parte %d' % n, fill='#222', font=f(64))
        for k in range(24): d.text((120, 280 + k * 54), 'Linha inventada número %d, só para experimentar a leitura.' % (k + 1 + n * 24), fill='#333', font=f(32))
        d.text((600, 1660), str(n + 1), fill='#777', font=f(30)); pages.append(g)
    pages[0].save(at('Contrato da luz.pdf'), save_all=True, append_images=pages[1:], resolution=150)
def died(folder):
    # after the tour, one sheet is there. It loses its clean copy and the list is only in the .tmp, with a second photograph half done
    import json, shutil
    f = os.path.join(folder, 'folhas.json'); l = json.load(open(f)); a = l[0]; shutil.copy(os.path.join(folder, a['i'] + '.o.jpg'), os.path.join(folder, 'meia.o.jpg')); os.remove(os.path.join(folder, a['i'] + '.f.jpg'))
    json.dump([a, dict(a, i='meia', l=0, a=0)], open(f + '.tmp', 'w')); os.remove(f); open(os.path.join(folder, 'lixo.o.jpg'), 'wb').write(b'x')
if __name__ == '__main__': import sys; make(sys.argv[1])
