import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState, type FormEvent, type InputHTMLAttributes } from 'react';
import type { DocumentType, Recipient, RecipientInput } from '@/shared/api/contracts';
import { ApiError, newIdempotencyKey } from '@/shared/api/http';
import { todayIn } from '@/shared/lib/dates';
import { Field } from '@/shared/ui/Field';
import { describeError } from '@/shared/ui/States';
import { paymentKeys, useRegisterRecipient } from './api';
import { digitsOnly, federalUnits, isAdult, isValidCnpj, isValidCpf, isValidEmail, parseMoney } from './recipientValidation';

type Name =
  | 'document'
  | 'name'
  | 'tradingName'
  | 'email'
  | 'phone'
  | 'birthdate'
  | 'monthlyIncome'
  | 'annualRevenue'
  | 'occupation'
  | 'zipCode'
  | 'street'
  | 'number'
  | 'complement'
  | 'neighborhood'
  | 'city'
  | 'state'
  | 'repName'
  | 'repDocument'
  | 'repEmail'
  | 'repPhone'
  | 'repBirthdate'
  | 'repMonthlyIncome'
  | 'repOccupation'
  | 'holderName'
  | 'bank'
  | 'branch'
  | 'branchDigit'
  | 'account'
  | 'accountDigit'
  | 'accountType';

type Values = Record<Name, string>;
type Errors = Partial<Record<Name | 'documentType', string>>;

/** Caminho do campo no corpo do POST, usado para casar os erros por campo do Problem Details. */
const apiPaths: Record<Name, string> = {
  document: 'document',
  name: 'name',
  tradingName: 'tradingName',
  email: 'email',
  phone: 'phone',
  birthdate: 'birthdate',
  monthlyIncome: 'monthlyIncome',
  annualRevenue: 'annualRevenue',
  occupation: 'occupation',
  zipCode: 'address.zipCode',
  street: 'address.street',
  number: 'address.number',
  complement: 'address.complement',
  neighborhood: 'address.neighborhood',
  city: 'address.city',
  state: 'address.state',
  repName: 'representative.name',
  repDocument: 'representative.document',
  repEmail: 'representative.email',
  repPhone: 'representative.phone',
  repBirthdate: 'representative.birthdate',
  repMonthlyIncome: 'representative.monthlyIncome',
  repOccupation: 'representative.occupation',
  holderName: 'bankAccount.holderName',
  bank: 'bankAccount.bank',
  branch: 'bankAccount.branch',
  branchDigit: 'bankAccount.branchDigit',
  account: 'bankAccount.account',
  accountDigit: 'bankAccount.accountDigit',
  accountType: 'bankAccount.type',
};

const empty = Object.fromEntries(Object.keys(apiPaths).map((name) => [name, ''])) as Values;

const normalizePath = (path: string) => path.replace(/^\$\./, '').toLowerCase();

/** Separa os erros do backend entre os campos do formulário e os que não têm campo correspondente. */
function serverErrors(error: unknown): { fields: Errors; other: string[] } {
  const fields: Errors = {};
  const other: string[] = [];
  if (!(error instanceof ApiError)) return { fields, other };
  for (const [key, messages] of Object.entries(error.fieldErrors)) {
    const path = normalizePath(key);
    const name = (Object.keys(apiPaths) as Name[]).find((candidate) => apiPaths[candidate].toLowerCase() === path);
    const message = messages[0];
    if (!message) continue;
    if (name) fields[name] = message;
    else if (path === 'documenttype') fields.documentType = message;
    else other.push(message);
  }
  return { fields, other };
}

function validate(values: Values, kind: DocumentType, today: string): Errors {
  const errors: Errors = {};
  const required = (name: Name, message: string) => {
    if (!values[name].trim()) errors[name] = message;
  };
  if (kind === 'cpf' ? !isValidCpf(values.document) : !isValidCnpj(values.document)) errors.document = kind === 'cpf' ? 'Informe um CPF válido.' : 'Informe um CNPJ válido.';
  required('name', kind === 'cpf' ? 'Informe o nome completo.' : 'Informe a razão social.');
  if (!isValidEmail(values.email)) errors.email = 'Informe um e-mail válido.';
  if (![10, 11].includes(digitsOnly(values.phone).length)) errors.phone = 'Informe o telefone com DDD (10 ou 11 dígitos).';
  if (kind === 'cpf') {
    if (!isAdult(values.birthdate, today)) errors.birthdate = 'Informe a data de nascimento; é preciso ser maior de idade.';
    if (parseMoney(values.monthlyIncome) === null) errors.monthlyIncome = 'Informe a renda mensal em reais.';
    required('occupation', 'Informe a profissão.');
  } else {
    if (parseMoney(values.annualRevenue) === null) errors.annualRevenue = 'Informe o faturamento anual em reais.';
    required('repName', 'Informe o nome do representante legal.');
    if (!isValidCpf(values.repDocument)) errors.repDocument = 'Informe o CPF válido do representante.';
    if (!isValidEmail(values.repEmail)) errors.repEmail = 'Informe um e-mail válido.';
    if (![10, 11].includes(digitsOnly(values.repPhone).length)) errors.repPhone = 'Informe o telefone com DDD (10 ou 11 dígitos).';
    if (!isAdult(values.repBirthdate, today)) errors.repBirthdate = 'Informe a data de nascimento; o representante deve ser maior de idade.';
    if (parseMoney(values.repMonthlyIncome) === null) errors.repMonthlyIncome = 'Informe a renda mensal em reais.';
    required('repOccupation', 'Informe a profissão do representante.');
  }
  if (digitsOnly(values.zipCode).length !== 8) errors.zipCode = 'Informe o CEP com 8 dígitos.';
  required('street', 'Informe a rua.');
  required('number', 'Informe o número.');
  required('neighborhood', 'Informe o bairro.');
  required('city', 'Informe a cidade.');
  if (!federalUnits.includes(values.state)) errors.state = 'Selecione a UF.';
  required('holderName', 'Informe o nome do titular da conta.');
  if (!/^\d{3}$/.test(values.bank.trim())) errors.bank = 'Informe o código do banco com 3 dígitos.';
  if (!/^\d{1,4}$/.test(digitsOnly(values.branch)) || /[^\d\s-]/.test(values.branch)) errors.branch = 'Informe a agência com até 4 dígitos.';
  if (values.branchDigit.trim().length > 2) errors.branchDigit = 'Use até 2 caracteres.';
  if (!/^\d{1,13}$/.test(digitsOnly(values.account)) || /[^\d\s.-]/.test(values.account)) errors.account = 'Informe a conta com até 13 dígitos, sem o dígito verificador.';
  if (!values.accountDigit.trim() || values.accountDigit.trim().length > 2) errors.accountDigit = 'Informe o dígito da conta (até 2 caracteres).';
  if (values.accountType !== 'checking' && values.accountType !== 'savings') errors.accountType = 'Selecione o tipo de conta.';
  return errors;
}

function toInput(values: Values, kind: DocumentType): RecipientInput {
  const text = (name: Name) => values[name].trim();
  const optional = (name: Name) => text(name) || null;
  return {
    documentType: kind,
    document: text('document'),
    name: text('name'),
    tradingName: kind === 'cnpj' ? optional('tradingName') : null,
    email: text('email'),
    phone: text('phone'),
    birthdate: kind === 'cpf' ? values.birthdate : null,
    monthlyIncome: kind === 'cpf' ? parseMoney(values.monthlyIncome) : null,
    annualRevenue: kind === 'cnpj' ? parseMoney(values.annualRevenue) : null,
    occupation: kind === 'cpf' ? text('occupation') : null,
    address: {
      street: text('street'),
      number: text('number'),
      complement: optional('complement'),
      neighborhood: text('neighborhood'),
      city: text('city'),
      state: values.state,
      zipCode: text('zipCode'),
    },
    representative:
      kind === 'cnpj'
        ? {
            name: text('repName'),
            document: text('repDocument'),
            email: text('repEmail'),
            phone: text('repPhone'),
            birthdate: values.repBirthdate,
            monthlyIncome: parseMoney(values.repMonthlyIncome) ?? 0,
            occupation: text('repOccupation'),
          }
        : null,
    bankAccount: {
      holderName: text('holderName'),
      bank: text('bank'),
      branch: text('branch'),
      branchDigit: optional('branchDigit'),
      account: text('account'),
      accountDigit: optional('accountDigit'),
      type: values.accountType === 'savings' ? 'savings' : 'checking',
    },
  };
}

/** Cadastro do recebedor (RF26): documento, dados cadastrais e conta bancária, enviados ao Payments. */
export function RecipientForm({ onRegistered, onCancel }: { onRegistered: (recipient: Recipient) => void; onCancel: () => void }) {
  const queryClient = useQueryClient();
  const register = useRegisterRecipient();
  const formRef = useRef<HTMLFormElement>(null);
  const titleRef = useRef<HTMLHeadingElement>(null);
  const [kind, setKind] = useState<DocumentType>('cpf');
  const [values, setValues] = useState<Values>({ ...empty, accountType: 'checking' });
  const [errors, setErrors] = useState<Errors>({});
  const [key, setKey] = useState(newIdempotencyKey);
  const [attempt, setAttempt] = useState(0);
  const server = serverErrors(register.error);
  const errorFor = (name: Name | 'documentType') => errors[name] ?? server.fields[name];

  useEffect(() => {
    titleRef.current?.focus();
  }, []);
  // Depois de cada envio com erro, o foco vai ao primeiro campo inválido.
  useEffect(() => {
    if (attempt) formRef.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus();
  }, [attempt]);

  const set = (name: Name, value: string) => setValues((previous) => ({ ...previous, [name]: value }));
  const input = (name: Name, label: string, attributes: InputHTMLAttributes<HTMLInputElement> = {}, hint?: string) => (
    <Field label={label} error={errorFor(name)} hint={hint}>
      {(props) => <input {...props} value={values[name]} onChange={(event) => set(name, event.target.value)} {...attributes} />}
    </Field>
  );

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const found = validate(values, kind, todayIn());
    setErrors(found);
    if (Object.keys(found).length) {
      setAttempt((count) => count + 1);
      return;
    }
    register.mutate(
      { input: toInput(values, kind), key },
      {
        onSuccess: (recipient) => {
          setKey(newIdempotencyKey());
          onRegistered(recipient);
        },
        onError: (error) => {
          if (error instanceof ApiError && !error.isTransient && !error.isSessionExpired) setKey(newIdempotencyKey());
          if (error instanceof ApiError && error.code === 'payments.recipient_already_exists') void queryClient.invalidateQueries({ queryKey: paymentKeys.recipient });
          setAttempt((count) => count + 1);
        },
      },
    );
  };

  const failure = register.error;
  const generalMessage =
    failure instanceof ApiError && failure.code === 'payments.recipient_already_exists'
      ? 'Você já possui uma conta de recebimento cadastrada. A situação foi atualizada.'
      : failure instanceof ApiError && failure.status === 400
        ? server.other.length
          ? `Revise os dados: ${server.other.join(' ')}`
          : Object.keys(server.fields).length
            ? null
            : 'Revise os dados informados.'
        : failure
          ? `${describeError(failure).title} ${describeError(failure).detail}`
          : null;

  return (
    <form ref={formRef} className="recipient-form" noValidate onSubmit={submit} aria-labelledby="recipient-form-title">
      <h3 id="recipient-form-title" ref={titleRef} tabIndex={-1}>
        Cadastrar conta de recebimento
      </h3>
      <p className="muted">
        Os dados são enviados ao provedor de pagamento, que faz a verificação de identidade. O InkLink guarda apenas a situação e os quatro últimos dígitos da conta. A pontuação
        de documento, telefone e CEP é opcional.
      </p>
      <fieldset className="form-section">
        <legend>Titular</legend>
        <Field label="Tipo de pessoa" error={errorFor('documentType')}>
          {(props) => (
            <select {...props} value={kind} onChange={(event) => setKind(event.target.value === 'cnpj' ? 'cnpj' : 'cpf')}>
              <option value="cpf">Pessoa física (CPF)</option>
              <option value="cnpj">Pessoa jurídica (CNPJ)</option>
            </select>
          )}
        </Field>
        <div className="form-grid">
          {input('document', kind === 'cpf' ? 'CPF' : 'CNPJ', { autoComplete: 'off', inputMode: kind === 'cpf' ? 'numeric' : 'text' })}
          {input('name', kind === 'cpf' ? 'Nome completo' : 'Razão social', { autoComplete: kind === 'cpf' ? 'name' : 'organization' })}
          {kind === 'cnpj' && input('tradingName', 'Nome fantasia (opcional)')}
          {input('email', 'E-mail', { type: 'email', autoComplete: 'email' })}
          {input('phone', 'Telefone com DDD', { type: 'tel', autoComplete: 'tel-national', inputMode: 'tel' })}
          {kind === 'cpf' && input('birthdate', 'Data de nascimento', { type: 'date', autoComplete: 'bday' })}
          {kind === 'cpf' && input('monthlyIncome', 'Renda mensal (R$)', { inputMode: 'decimal', placeholder: '5.000,00' })}
          {kind === 'cpf' && input('occupation', 'Profissão', { placeholder: 'Tatuador' })}
          {kind === 'cnpj' && input('annualRevenue', 'Faturamento anual (R$)', { inputMode: 'decimal', placeholder: '120.000,00' })}
        </div>
      </fieldset>
      <fieldset className="form-section">
        <legend>Endereço</legend>
        <div className="form-grid">
          {input('zipCode', 'CEP', { autoComplete: 'postal-code', inputMode: 'numeric' })}
          {input('street', 'Rua', { autoComplete: 'address-line1' })}
          {input('number', 'Número')}
          {input('complement', 'Complemento (opcional)', { autoComplete: 'address-line2' })}
          {input('neighborhood', 'Bairro')}
          {input('city', 'Cidade', { autoComplete: 'address-level2' })}
          <Field label="UF" error={errorFor('state')}>
            {(props) => (
              <select {...props} value={values.state} autoComplete="address-level1" onChange={(event) => set('state', event.target.value)}>
                <option value="">Selecione…</option>
                {federalUnits.map((unit) => (
                  <option key={unit} value={unit}>
                    {unit}
                  </option>
                ))}
              </select>
            )}
          </Field>
        </div>
      </fieldset>
      {kind === 'cnpj' && (
        <fieldset className="form-section">
          <legend>Representante legal</legend>
          <p className="muted">Pessoa que responde pela empresa. Usa o mesmo endereço informado acima.</p>
          <div className="form-grid">
            {input('repName', 'Nome completo do representante')}
            {input('repDocument', 'CPF do representante', { inputMode: 'numeric', autoComplete: 'off' })}
            {input('repEmail', 'E-mail do representante', { type: 'email' })}
            {input('repPhone', 'Telefone do representante', { type: 'tel', inputMode: 'tel' })}
            {input('repBirthdate', 'Nascimento do representante', { type: 'date' })}
            {input('repMonthlyIncome', 'Renda mensal do representante (R$)', { inputMode: 'decimal' })}
            {input('repOccupation', 'Profissão do representante')}
          </div>
        </fieldset>
      )}
      <fieldset className="form-section">
        <legend>Conta bancária</legend>
        <p className="muted">A conta deve pertencer ao titular do {kind === 'cpf' ? 'CPF' : 'CNPJ'} informado.</p>
        <div className="form-grid">
          {input('holderName', 'Nome do titular da conta')}
          {input('bank', 'Código do banco', { inputMode: 'numeric', maxLength: 3, placeholder: '341' }, '3 dígitos, por exemplo 341.')}
          {input('branch', 'Agência', { inputMode: 'numeric', maxLength: 5 })}
          {input('branchDigit', 'Dígito da agência (opcional)', { maxLength: 2 })}
          {input('account', 'Conta', { inputMode: 'numeric', maxLength: 15 })}
          {input('accountDigit', 'Dígito da conta', { maxLength: 2 })}
          <Field label="Tipo de conta" error={errorFor('accountType')}>
            {(props) => (
              <select {...props} value={values.accountType} onChange={(event) => set('accountType', event.target.value)}>
                <option value="checking">Conta corrente</option>
                <option value="savings">Conta poupança</option>
              </select>
            )}
          </Field>
        </div>
      </fieldset>
      {generalMessage && (
        <p className="notice error" role="alert">
          {generalMessage}
        </p>
      )}
      <div className="form-actions">
        <button type="button" className="button outline" onClick={onCancel}>
          Cancelar
        </button>
        <button type="submit" className="button red" disabled={register.isPending}>
          {register.isPending ? 'Enviando…' : 'Enviar cadastro'}
        </button>
      </div>
    </form>
  );
}
