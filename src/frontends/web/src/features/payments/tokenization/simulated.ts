// Tokenização simulada (somente Development e Testing, `cardTokenization.kind = "simulated"`).
// Nenhum dado do cartão sai do navegador: o token `sim_<bandeira>_<quatro últimos dígitos>` é
// gerado aqui e interpretado pelo adaptador simulado do Payments (finais 0002, 0051 e 3220).

export type CardBrand = 'visa' | 'mastercard' | 'elo' | 'amex';

// Faixas de BIN (6 dígitos) da Elo; verificadas antes de Visa, porque algumas começam com 4.
const eloRanges: [number, number][] = [
  [401178, 401179], [431274, 431274], [438935, 438935], [451416, 451416], [457393, 457393], [457631, 457632],
  [504175, 504175], [506699, 506778], [509000, 509999], [627780, 627780], [636297, 636297], [636368, 636368],
  [650031, 650033], [650035, 650051], [650405, 650439], [650485, 650538], [650541, 650598], [650700, 650718],
  [650720, 650727], [650901, 650978], [651652, 651679], [655000, 655019], [655021, 655058],
];

export function cardDigits(value: string): string {
  return value.replace(/\D/g, '');
}

/** Bandeira pelo prefixo do número (Visa por padrão, como o adaptador simulado). */
export function detectBrand(number: string): CardBrand {
  const digits = cardDigits(number);
  const bin = Number(digits.slice(0, 6));
  if (digits.length >= 6 && eloRanges.some(([from, to]) => bin >= from && bin <= to)) return 'elo';
  if (/^3[47]/.test(digits)) return 'amex';
  const two = Number(digits.slice(0, 2));
  const four = Number(digits.slice(0, 4));
  if ((two >= 51 && two <= 55) || (four >= 2221 && four <= 2720)) return 'mastercard';
  return 'visa';
}

export function simulatedCardToken(number: string): string {
  const digits = cardDigits(number);
  return `sim_${detectBrand(digits)}_${digits.slice(-4)}`;
}
