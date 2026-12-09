// Conferências locais do cadastro do recebedor. O backend do Payments é a autoridade: estas regras
// apenas antecipam os erros mais comuns, com a pontuação aceita como no contrato.

export const federalUnits = ['AC', 'AL', 'AP', 'AM', 'BA', 'CE', 'DF', 'ES', 'GO', 'MA', 'MT', 'MS', 'MG', 'PA', 'PB', 'PR', 'PE', 'PI', 'RJ', 'RN', 'RS', 'RO', 'RR', 'SC', 'SP', 'SE', 'TO'];

export function digitsOnly(value: string): string {
  return value.replace(/\D/g, '');
}

export function isValidCpf(value: string): boolean {
  const digits = digitsOnly(value);
  if (digits.length !== 11 || /^(\d)\1{10}$/.test(digits)) return false;
  const check = (length: number) => {
    let sum = 0;
    for (let i = 0; i < length; i++) sum += Number(digits[i]) * (length + 1 - i);
    const rest = (sum * 10) % 11;
    return rest === 10 ? 0 : rest;
  };
  return check(9) === Number(digits[9]) && check(10) === Number(digits[10]);
}

/** CNPJ numérico ou alfanumérico (IN RFB 2.229/2024): 12 caracteres [0-9A-Z] e 2 dígitos verificadores. */
export function isValidCnpj(value: string): boolean {
  const text = value.toUpperCase().replace(/[\s./-]/g, '');
  if (!/^[0-9A-Z]{12}\d{2}$/.test(text) || /^(\d)\1{13}$/.test(text)) return false;
  const values = Array.from(text, (char) => char.charCodeAt(0) - 48);
  const check = (length: number) => {
    const weights = length === 12 ? [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2] : [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
    const sum = weights.reduce((total, weight, i) => total + (values[i] ?? 0) * weight, 0);
    const rest = sum % 11;
    return rest < 2 ? 0 : 11 - rest;
  };
  return check(12) === values[12] && check(13) === values[13];
}

export function isValidEmail(value: string): boolean {
  return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value.trim());
}

/** Valor em reais (aceita "5.000,00" e "5000.00"); positivo e com até duas casas. */
export function parseMoney(text: string): number | null {
  const trimmed = text.trim();
  const normalized = trimmed.includes(',') ? trimmed.replace(/\./g, '').replace(',', '.') : trimmed;
  if (!/^\d+(\.\d{1,2})?$/.test(normalized)) return null;
  const value = Number(normalized);
  return value > 0 && value < 1e12 ? value : null;
}

/** Data civil (yyyy-MM-dd) de alguém com pelo menos 18 anos em `today`. */
export function isAdult(birthdate: string, today: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(birthdate)) return false;
  const limit = `${Number(today.slice(0, 4)) - 18}${today.slice(4)}`;
  return birthdate <= limit && birthdate >= '1900-01-01';
}
