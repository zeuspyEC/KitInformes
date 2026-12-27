// Formato IEEE de conferencia (dos columnas, Times 10, tablas en romanos arriba, figuras abajo) para los informes en Word.
//   const I = require('./ieee.cjs').nuevo({ titulo, autores, afiliacion, resumen, claves });  ...  I.guardar('salida/x.docx')
const fs = require('fs'), d = require('docx');
const { Paragraph, TextRun, ImageRun, Table, TableRow, TableCell, WidthType, AlignmentType: A, BorderStyle, SectionType } = d, T = 'Times New Roman';
const ROMANO = (n) => [[50, 'L'], [40, 'XL'], [10, 'X'], [9, 'IX'], [5, 'V'], [4, 'IV'], [1, 'I']].reduce(([s, r], [v, l]) => { while (r >= v) { s += l; r -= v; } return [s, r]; }, ['', n])[0];
exports.nuevo = ({ titulo, autores, afiliacion, resumen, claves }) => {
  const secciones = []; let hijos, columnas = 0, fig = 0, tab = 0, h1 = 0, h2 = 0;
  const abrir = (n) => { if (n !== columnas) { hijos = []; columnas = n; secciones.push({ n, hijos }); } };
  const run = (t, o = {}) => new TextRun({ text: t, font: T, size: 20, ...o });
  const partes = (x, size = 20, o = {}) => x.split(/(\*\*[^*]+\*\*|\*[^*\s][^*]*\*|`[^`]+`|\[\[[^\]]+\]\])/).filter(Boolean).map((s) => s.startsWith('**') ? run(s.slice(2, -2), { ...o, bold: true, size }) : /^\*[^*]+\*$/.test(s) ? run(s.slice(1, -1), { ...o, italics: true, size }) : s.startsWith('`') ? new TextRun({ text: s.slice(1, -1), font: 'Consolas', size: size - 2 }) : s.startsWith('[[') ? new d.ExternalHyperlink({ link: s.slice(2, -2), children: [run(s.slice(2, -2), { size, color: '0563C1', underline: {} })] }) : run(s, { ...o, size }));
  const pon = (o) => hijos.push(new Paragraph(o));
  const P = (t, o = {}) => pon({ children: partes(t), alignment: A.JUSTIFIED, indent: { firstLine: 202 }, spacing: { after: 60, line: 240 }, ...o });
  const L = (t) => pon({ children: [run('•\t'), ...partes(t)], tabStops: [{ type: d.TabStopType.LEFT, position: 300 }], alignment: A.JUSTIFIED, indent: { left: 300, hanging: 180 }, spacing: { after: 40, line: 240 } });
  const H1 = (t, suelto) => { if (!suelto) { h1++; h2 = 0; } pon({ heading: d.HeadingLevel.HEADING_1, keepNext: true, alignment: A.CENTER, spacing: { before: 180, after: 80 }, children: [run((suelto ? '' : ROMANO(h1) + '. ') + t, { smallCaps: true })] }); };
  const H2 = (t) => { h2++; pon({ heading: d.HeadingLevel.HEADING_2, keepNext: true, spacing: { before: 120, after: 60 }, children: [run(String.fromCharCode(64 + h2) + '. ' + t, { italics: true })] }); };
  const ancho = () => (columnas === 1 ? 696 : 334);
  function FIG(archivo, texto, maxH = 460, w0) {
    const b = fs.readFileSync(archivo), w = b.readUInt32BE(16), h = b.readUInt32BE(20), k = Math.min((w0 || ancho()) / w, maxH / h); fig++;
    pon({ alignment: A.CENTER, keepNext: true, spacing: { before: 100, after: 40 }, children: [new ImageRun({ type: 'png', data: b, transformation: { width: Math.round(w * k), height: Math.round(h * k) } })] });
    pon({ alignment: columnas === 1 ? A.CENTER : A.JUSTIFIED, spacing: { after: 140 }, children: partes(`Fig. ${fig}. ${texto}`, 16) });
  }
  function TABLA(texto, cab, filas, anchos) {
    tab++; const total = columnas === 1 ? 10440 : 5040, an = anchos.map((x) => Math.round(total * x / 100)), l = { style: BorderStyle.SINGLE, size: 6, color: '000000' }, no = { style: BorderStyle.NONE, size: 0, color: 'FFFFFF' }, fina = { style: BorderStyle.SINGLE, size: 2, color: 'BBBBBB' };
    pon({ alignment: A.CENTER, keepNext: true, spacing: { before: 120, after: 0 }, children: [run(`TABLA ${ROMANO(tab)}`, { size: 16 })] });
    pon({ alignment: A.CENTER, keepNext: true, spacing: { after: 60 }, children: [run(texto, { size: 16, smallCaps: true })] });
    const fila = (cs, enc, fin) => new TableRow({ tableHeader: enc, cantSplit: true, children: cs.map((c, i) => new TableCell({ width: { size: an[i], type: WidthType.DXA }, borders: { left: no, right: no, top: enc ? l : no, bottom: enc || fin ? l : fina }, margins: { top: 30, bottom: 30, left: 60, right: 60 }, children: [new Paragraph({ alignment: A.LEFT, keepNext: !fin && filas.length < 14, children: partes(String(c), 16, enc ? { bold: true } : {}) })] })) });
    hijos.push(new Table({ width: { size: total, type: WidthType.DXA }, columnWidths: an, layout: d.TableLayoutType.FIXED, rows: [fila(cab, true), ...filas.map((f, i) => fila(f, false, i === filas.length - 1))] }));
    pon({ spacing: { after: 100 }, children: [] });
  }
  function CODE(texto, codigo) {
    pon({ keepNext: true, spacing: { before: 80, after: 30 }, children: partes(`*${texto}*`, 17) });
    const ls = codigo.replace(/\r/g, '').trimEnd().split('\n'); ls.forEach((x, i) => pon({ keepNext: i < ls.length - 1, spacing: { after: 0, line: 200 }, shading: { type: d.ShadingType.CLEAR, fill: 'F3F3F3', color: 'auto' }, children: [new TextRun({ text: x || ' ', font: 'Consolas', size: 14 })] }));
    pon({ spacing: { after: 80 }, children: [] });
  }
  abrir(1);
  pon({ alignment: A.CENTER, spacing: { after: 160 }, children: [run(titulo, { size: 48 })] });
  pon({ alignment: A.CENTER, spacing: { after: 20 }, children: [run(autores, { size: 22 })] });
  afiliacion.forEach((x, i) => pon({ alignment: A.CENTER, spacing: { after: i === afiliacion.length - 1 ? 240 : 10 }, children: partes(x, 20, i < 2 ? { italics: true } : {}) }));
  abrir(2);
  pon({ alignment: A.JUSTIFIED, spacing: { after: 100 }, children: [run('Resumen', { bold: true, italics: true, size: 18 }), run('—' + resumen, { bold: true, size: 18 })] });
  pon({ alignment: A.JUSTIFIED, spacing: { after: 60 }, children: [run('Palabras clave', { bold: true, italics: true, size: 18 }), run('—' + claves, { bold: true, size: 18 })] });
  const REF = (rs) => rs.forEach((r, i) => pon({ children: partes(`[${i + 1}]  ${r}`, 16), alignment: A.LEFT, indent: { left: 320, hanging: 320 }, spacing: { after: 40 } }));
  const guardar = (f) => {
    const pie = new d.Footer({ children: [new Paragraph({ alignment: A.CENTER, children: [new TextRun({ font: T, size: 16, children: [d.PageNumber.CURRENT] })] })] });
    const est = (id, name) => ({ id, name, basedOn: 'Normal', next: 'Normal', quickFormat: true, run: { font: T, size: 20, color: '000000' } });
    const doc = new d.Document({ creator: autores, title: titulo, styles: { default: { document: { run: { font: T, size: 20 } } }, paragraphStyles: [est('Heading1', 'Heading 1'), est('Heading2', 'Heading 2')] },
      sections: secciones.map((s, i) => ({ properties: { type: i ? SectionType.CONTINUOUS : undefined, page: { size: { width: 12240, height: 15840 }, margin: { top: 1080, bottom: 1080, left: 900, right: 900 } }, column: s.n === 2 ? { count: 2, space: 360, equalWidth: true } : undefined }, footers: { default: pie }, children: s.hijos })) });
    return d.Packer.toBuffer(doc).then((b) => { fs.writeFileSync(f, b); console.log(`Figuras ${fig} · Tablas ${tab} -> ${f}`); });
  };
  return { P, L, H1, H2, FIG, TABLA, CODE, REF, guardar, unaColumna: () => abrir(1), dosColumnas: () => abrir(2), sigFig: () => fig + 1, sigTab: () => ROMANO(tab + 1), salto: () => pon({ children: [new d.PageBreak()] }) };
};
