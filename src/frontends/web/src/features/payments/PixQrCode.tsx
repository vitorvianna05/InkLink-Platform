import qrcode from 'qrcode-generator';
import { useMemo } from 'react';

const QUIET_ZONE = 4;

/** Bytes UTF-8 como caracteres de 8 bits: o codificador usa o byte baixo de cada caractere no modo Byte. */
function utf8ByteString(text: string): string {
  return Array.from(new TextEncoder().encode(text), (byte) => String.fromCharCode(byte)).join('');
}

/** Caminho SVG com os módulos escuros, agrupando sequências horizontais de cada linha. */
function qrPath(text: string): { size: number; path: string } | null {
  try {
    const code = qrcode(0, 'M');
    code.addData(utf8ByteString(text), 'Byte');
    code.make();
    const count = code.getModuleCount();
    let path = '';
    for (let row = 0; row < count; row++) {
      let column = 0;
      while (column < count) {
        if (!code.isDark(row, column)) {
          column++;
          continue;
        }
        const start = column;
        while (column < count && code.isDark(row, column)) column++;
        path += `M${start + QUIET_ZONE} ${row + QUIET_ZONE}h${column - start}v1h-${column - start}z`;
      }
    }
    return { size: count + QUIET_ZONE * 2, path };
  } catch {
    return null;
  }
}

/**
 * QR Code do Pix desenhado no navegador a partir do código copia e cola (sem imagem hospedada pelo
 * provedor). A alternativa textual é o próprio código copia e cola exibido ao lado.
 */
export function PixQrCode({ value }: { value: string }) {
  const qr = useMemo(() => qrPath(value), [value]);
  if (!qr) return null;
  return (
    <svg className="pix-qr" viewBox={`0 0 ${qr.size} ${qr.size}`} role="img" aria-label="QR Code do Pix. Como alternativa, use o código copia e cola." shapeRendering="crispEdges">
      <rect width={qr.size} height={qr.size} fill="#ffffff" />
      <path d={qr.path} fill="#191818" />
    </svg>
  );
}
