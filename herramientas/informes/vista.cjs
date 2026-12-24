// Renderiza páginas de un PDF a PNG para revisarlas:  node vista.cjs <pdf> <carpeta> [1,2,5]
// En Windows, pdf-to-png-converter arma las rutas de pdfjs con «\» y las versiones nuevas de pdfjs exigen «/» al final
// («Invalid factory url … must include trailing slash»): se normalizan aquí, sin tocar node_modules. Además sus recursos se
// buscan desde esta carpeta, así que se resuelven las rutas recibidas y se trabaja desde aquí (funciona desde cualquier lugar).
const path = require('path');
const np = require(path.join(__dirname, 'node_modules/pdf-to-png-converter/out/normalizePath.js')); // el paquete no lo exporta: por ruta (mismo módulo en caché)
const normalizar = np.normalizePath;
np.normalizePath = (p) => normalizar(p).replace(/\\/g, '/');
const { pdfToPng } = require('pdf-to-png-converter');
const [pdf, out, paginas] = process.argv.slice(2).map((x, i) => (i < 2 && x ? path.resolve(x) : x));
process.chdir(__dirname);
pdfToPng(pdf, { outputFolder: path.relative(__dirname, out), // la biblioteca la toma relativa a la carpeta de trabajo
  viewportScale: 0.6, pagesToProcess: paginas ? paginas.split(',').map(Number) : undefined, outputFileMaskFunc: (n) => `p${String(n).padStart(2, '0')}.png` })
  .then((r) => console.log(r.length, 'páginas'));
