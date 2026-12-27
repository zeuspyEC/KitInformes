// Formato de talleres de la EPN (2026-B): Times 11, encabezado en tabla con sello, título de figura y tabla arriba, fuente abajo.
//   const T = require('./taller.cjs').nuevo({ tipo, titulo, nombre, sello: 'sello.png' });  T.H1('Objetivos'); T.P('…'); T.FIG('a.png', 'Título', 'captura propia.'); T.guardar('x.docx')
const fs = require('fs'), d = require('docx');
const { Paragraph, TextRun, ImageRun, Table, TableRow, TableCell, WidthType, AlignmentType: A, BorderStyle } = d, T = 'Times New Roman', W = 9070, CM = 567;
exports.nuevo = ({ tipo, titulo, nombre, sello, materia = 'AUDITORÍA INFORMÁTICA' }) => {
  const hijos = []; let fig = 0, tab = 0, h = [0, 0, 0];
  const run = (t, o = {}) => new TextRun({ text: t, font: T, size: 22, ...o });
  const partes = (x, size = 22, o = {}) => String(x).split(/(\*\*[^*]+\*\*|\*[^*\s][^*]*\*|`[^`]+`|\[\[[^\]]+\]\])/).filter(Boolean).map((s) =>
    s.startsWith('**') ? run(s.slice(2, -2), { ...o, bold: true, size }) : /^\*[^*]+\*$/.test(s) ? run(s.slice(1, -1), { ...o, italics: true, size })
      : s.startsWith('`') ? new TextRun({ text: s.slice(1, -1), font: 'Consolas', size: size - 3 })
        : s.startsWith('[[') ? new d.ExternalHyperlink({ link: s.slice(2, -2), children: [run(s.slice(2, -2), { size, color: '0563C1', underline: {} })] }) : run(s, { ...o, size }));
  const pon = (o) => hijos.push(new Paragraph(o));
  const P = (t, o = {}) => pon({ children: partes(t), alignment: A.JUSTIFIED, spacing: { after: 120, line: 240 }, ...o });
  const L = (t) => pon({ children: partes(t), numbering: { reference: 'v', level: 0 }, alignment: A.JUSTIFIED, spacing: { after: 60, line: 240 } });
  const H = (n) => (t) => { h[n]++; h.fill(0, n + 1); pon({ heading: d.HeadingLevel[`HEADING_${n + 1}`], keepNext: true, spacing: { before: n ? 180 : 260, after: 100 }, children: [run(h.slice(0, n + 1).join('.') + (n ? ' ' : '. ') + t, { bold: true, size: [26, 24, 22][n], italics: n === 2 })] }); };
  const cab = (n, t) => pon({ alignment: A.CENTER, keepNext: true, spacing: { before: 140, after: 60 }, children: [run(`${n}. `, { bold: true, size: 20 }), ...partes(t, 20, { bold: true })] });
  const fuente = (t) => pon({ alignment: A.CENTER, spacing: { before: 40, after: 160 }, children: partes('Fuente: ' + t, 18) });
  function FIG(archivo, texto, f = 'elaboración propia.', w0 = 600, maxH = 560) {
    const b = fs.readFileSync(archivo), w = b.readUInt32BE(16), al = b.readUInt32BE(20), k = Math.min(w0 / w, maxH / al); fig++;
    cab(`Figura ${fig}`, texto);
    pon({ alignment: A.CENTER, keepNext: true, spacing: { after: 0 }, children: [new ImageRun({ type: 'png', data: b, transformation: { width: Math.round(w * k), height: Math.round(al * k) }, altText: { title: texto, description: texto, name: texto } })] });
    fuente(f); return fig;
  }
  const li = { style: BorderStyle.SINGLE, size: 4, color: '7F7F7F' };
  const COLOR = { 'Crítico': 'F4B6B0', Alto: 'F9D9C2', Medio: 'FCF0C3', Bajo: 'DDEFD9', Cumple: 'DDEFD9', 'Cumple en parte': 'FCF0C3', 'No cumple': 'F9D9C2' };
  function TABLA(texto, cabs, filas, anchos, f = 'elaboración propia.') {
    tab++; cab(`Tabla ${tab}`, texto); const an = anchos.map((x) => Math.round(W * x / 100));
    const fila = (cs, enc) => new TableRow({ tableHeader: enc, cantSplit: true, children: cs.map((c, i) => new TableCell({ width: { size: an[i], type: WidthType.DXA }, borders: { left: li, right: li, top: li, bottom: li }, margins: { top: 40, bottom: 40, left: 70, right: 70 },
      shading: enc ? { type: d.ShadingType.CLEAR, fill: '1F3864', color: 'auto' } : COLOR[String(c).replace(/ \(.*/, '')] ? { type: d.ShadingType.CLEAR, fill: COLOR[String(c).replace(/ \(.*/, '')], color: 'auto' } : undefined,
      children: String(c).split('\n').map((x) => new Paragraph({ alignment: A.LEFT, spacing: { after: 0, line: 228 }, keepNext: enc, children: partes(x, 18, enc ? { bold: true, color: 'FFFFFF' } : {}) })) })) });
    hijos.push(new Table({ width: { size: W, type: WidthType.DXA }, columnWidths: an, layout: d.TableLayoutType.FIXED, alignment: A.CENTER, rows: [...(cabs ? [fila(cabs, true)] : []), ...filas.map((x) => fila(x, false))] }));
    fuente(f); return tab;
  }
  const REF = (rs) => rs.forEach((r, i) => pon({ children: partes(`[${i + 1}]\t${r}`, 20), tabStops: [{ type: d.TabStopType.LEFT, position: 480 }], alignment: A.LEFT, indent: { left: 480, hanging: 480 }, spacing: { after: 70 } }));
  // Encabezado del formato: sello, institución y número.
  const c = (hs, w, o = {}) => new TableCell({ width: { size: w, type: WidthType.DXA }, verticalAlign: d.VerticalAlign.CENTER, borders: { left: li, right: li, top: li, bottom: li }, margins: { top: 50, bottom: 50, left: 80, right: 80 }, children: hs, ...o });
  const pc = (t, o = {}) => new Paragraph({ alignment: A.CENTER, spacing: { after: 30 }, children: [run(t, o)] });
  hijos.push(new Table({ width: { size: W, type: WidthType.DXA }, columnWidths: [1500, 7570], layout: d.TableLayoutType.FIXED, rows: [
    new TableRow({ children: [c([new Paragraph({ alignment: A.CENTER, children: [new ImageRun({ type: 'png', data: fs.readFileSync(sello), transformation: { width: 62, height: 72 } })] })], 1500, { rowSpan: 2 }),
      c([pc('ESCUELA POLITÉCNICA NACIONAL', { bold: true, size: 26 }), pc(materia, { bold: true, size: 24 })], 7570)] }),
    new TableRow({ children: [c([pc(tipo, { bold: true, size: 22 }), pc('NOMBRE: ' + nombre, { size: 20 })], 7570)] })] }));
  pon({ alignment: A.CENTER, spacing: { before: 260, after: 200 }, children: [run(titulo, { bold: true, size: 30 })] });
  const guardar = (f) => {
    const pie = new d.Footer({ children: [new Paragraph({ alignment: A.CENTER, children: [new TextRun({ font: T, size: 18, children: ['Página ', d.PageNumber.CURRENT, ' de ', d.PageNumber.TOTAL_PAGES] })] })] });
    const est = (n) => ({ id: `Heading${n}`, name: `heading ${n}`, basedOn: 'Normal', next: 'Normal', quickFormat: true, run: { font: T, color: '000000' }, paragraph: { outlineLevel: n - 1 } });
    const doc = new d.Document({ creator: nombre, title: titulo, features: { updateFields: false }, styles: { default: { document: { run: { font: T, size: 22 } } }, paragraphStyles: [1, 2, 3].map(est) },
      numbering: { config: [{ reference: 'v', levels: [{ level: 0, format: d.LevelFormat.BULLET, text: '•', alignment: A.LEFT, style: { paragraph: { indent: { left: 500, hanging: 250 } } } }] }] },
      sections: [{ properties: { page: { size: { width: 11906, height: 16838 }, margin: { top: 2.5 * CM, bottom: 2.5 * CM, left: 2.5 * CM, right: 2.5 * CM } } }, footers: { default: pie }, children: hijos }] });
    return d.Packer.toBuffer(doc).then((b) => { fs.writeFileSync(f, b); console.log(`Figuras ${fig} · Tablas ${tab} -> ${f}`); });
  };
  return { P, L, H1: H(0), H2: H(1), H3: H(2), FIG, TABLA, REF, guardar, sigFig: () => fig + 1, sigTab: () => tab + 1, salto: () => pon({ children: [new d.PageBreak()] }) };
};
