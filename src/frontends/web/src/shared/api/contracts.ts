// Contratos consumidos pelo website, espelhando os OpenAPI dos serviços (camelCase).
// Fonte oficial: /swagger do Gateway e docs/development/consumer-contracts.md.

export type Uuid = string;
/** Data civil no formato yyyy-MM-dd. */
export type LocalDate = string;
/** Instante ISO 8601 com offset. */
export type Instant = string;

export interface Page<T> {
  items: T[];
  nextCursor: string | null;
  hasMore: boolean;
  total: number;
  resumeCursor?: string | null;
}

// Identity
export interface Profile {
  id: Uuid;
  displayName: string;
  roles?: string[];
  /** Foto de perfil (512 px) e miniatura (128 px); endereços assinados de curta duração quando privada. */
  photoUrl?: string | null;
  photoThumbnailUrl?: string | null;
}

// Catalog
export interface ArtistCard {
  id: Uuid;
  name: string;
  studios?: Studio[];
  /** Compatibilidade temporária com consumidores Catalog v1. */
  studio?: string;
  city: string;
  styles: string[];
  startingPrice: number;
  /** Foto pública do artista, projetada a partir da Identity (decisão 0018). */
  photoUrl?: string | null;
  photoThumbnailUrl?: string | null;
}

export interface Studio {
  id: Uuid;
  name: string;
}

export interface ArtistProfile extends ArtistCard {
  biography: string;
}

export interface Artwork {
  id: Uuid;
  title: string;
  /** Variante de detalhe (1600 px) ou URL externa legada. */
  imageUrl: string;
  alternativeText: string;
  style: string;
  referencePrice: number | null;
  /** Variante de card (480 px); igual a imageUrl em obras legadas. Opcional para respostas anteriores. */
  thumbnailUrl?: string;
  /** Obra publicada por URL antes do upload (decisão 0018): a imagem deve ser substituída. */
  externalImage?: boolean;
}

export type ArtworkKind = 'tattoos' | 'flashes';

export interface Suggestion {
  category: string;
  value: string;
  relevance: number;
}

export interface ArtistInput {
  name: string;
  city: string;
  biography: string;
  styles: string[];
  startingPrice: number;
}

export interface ArtworkInput {
  title: string;
  alternativeText: string;
  style: string;
  referencePrice: number | null;
  /** Arquivo da imagem; obrigatório na criação e opcional na edição (mantém a atual). */
  image: File | null;
}

// Engagements
export type EngagementState = 'Negotiating' | 'Agreed' | 'Closing' | 'Closed';
/** PaymentPending (P15): proposta reservada por uma cobrança ativa; não pode ser substituída. */
export type ProposalState = 'Pending' | 'PaymentPending' | 'Superseded' | 'Accepted';

export interface FlashSnapshot {
  id: Uuid;
  title: string;
  imageUrl: string;
  alternativeText: string;
  style: string;
  referencePrice: number | null;
}

export interface CatalogSnapshot {
  artistId: Uuid;
  name: string;
  studio?: string;
  studios?: Studio[];
  legacyStudio?: string | null;
  city: string;
  startingPrice: number;
  flash: FlashSnapshot | null;
}

export interface Proposal {
  id: Uuid;
  description: string;
  amount: number;
  currency: string;
  state: ProposalState;
  createdAt: Instant;
  acceptedAt: Instant | null;
}

export interface Engagement {
  id: Uuid;
  clientId: Uuid;
  artistAccountId: Uuid;
  idea: string;
  bodyRegion: string;
  approximateSizeCm: number;
  catalog: CatalogSnapshot;
  state: EngagementState;
  createdAt: Instant;
  revision: number;
  currentProposalId: Uuid | null;
  currentProposal: Proposal | null;
}

export interface EngagementRequest {
  artistId: Uuid;
  idea: string;
  bodyRegion: string;
  approximateSizeCm: number;
  flashId?: Uuid | null;
}

export type LifecycleKind = 'Close' | 'Activate';
export type LifecycleOperationStatus = 'Pending' | 'Completed' | 'Rejected' | 'Quarantined';

export interface LifecycleOperation {
  id: Uuid;
  engagementId: Uuid;
  kind: LifecycleKind;
  status: LifecycleOperationStatus;
  attempts: number;
  error: string | null;
  updatedAt: Instant;
}

export interface LifecycleStatus {
  requiresReservation: boolean;
  state: EngagementState;
  operations: LifecycleOperation[];
}

// Messaging
export interface Message {
  id: Uuid;
  conversationId: Uuid;
  authorId: Uuid;
  body: string;
  createdAt: Instant;
  sequence: number;
}

export interface Conversation {
  id: Uuid;
  engagementId: Uuid;
  clientId: Uuid;
  artistAccountId: Uuid;
  writingBlocked: boolean;
  createdAt: Instant;
  lastMessage: Message | null;
  counterpart: { id: Uuid; displayName: string; photoUrl?: string | null; photoThumbnailUrl?: string | null };
  engagementState: EngagementState;
}

// Scheduling
export interface TimeWindow {
  /** HH:mm ou HH:mm:ss, hora local do artista. */
  start: string;
  end: string;
}

export interface Availability {
  artistId: Uuid;
  date: LocalDate;
  timeZoneId: string;
  windows: TimeWindow[];
  busy: { start: Instant; end: Instant }[];
  guaranteesReservation: boolean;
}

export interface Reservation {
  id: Uuid;
  operationId: Uuid;
  engagementId: Uuid;
  clientId: Uuid;
  artistId: Uuid;
  start: Instant;
  end: Instant;
  localDate: LocalDate;
  timeZoneId: string;
  clientName: string;
  artistName: string;
  project: string;
  proposalId: Uuid;
  referenceAmount: number;
  confirmedAt: Instant;
  state: string;
  currency: string;
}

export interface ArtistCalendarContext {
  artistId: Uuid;
  timeZoneId: string;
  observedAt: Instant;
}

export interface SessionCompletion {
  reservationId: Uuid;
  artistId: Uuid;
  clientId: Uuid;
  engagementId: Uuid;
  completedAt: Instant;
  amount: number;
  currency: string;
}

// Finance
export type EntryKind = 'Receipt' | 'Cost';

export interface LedgerEntry {
  id: Uuid;
  artistId: Uuid;
  kind: EntryKind | string;
  description: string;
  amount: number;
  signedAmount: number;
  effectiveDate: LocalDate;
  engagementId: Uuid | null;
  originalEntryId: Uuid | null;
  timeZoneId: string;
  createdAt: Instant;
  currency: string;
}

export interface EntryInput {
  kind: EntryKind;
  description: string;
  amount: number;
  effectiveDate: LocalDate;
  engagementId?: Uuid | null;
}

export interface Dashboard {
  from: LocalDate;
  to: LocalDate;
  timeZoneId: string;
  financial: { received: number; costs: number; estimatedProfit: number; estimatedMargin: number };
  completedSessions: number;
  clientsServed: number;
  averageSessionValue: number;
  scheduledReservations: number;
  scheduledValue: number;
  currentActiveConversations: number;
  scheduleObservedAt: Instant;
  conversationsObservedAt: Instant;
  generatedAt: Instant;
  currency: string;
  conversationBasis: string;
}

// Payments (P15, contracts/p15-payments.md). Valores em reais com duas casas decimais.
export type PaymentMethod = 'pix' | 'card';
export type ChargeStatus = 'processing' | 'pending' | 'paid' | 'refused' | 'expired' | 'canceled' | 'failed' | 'refunded' | 'disputed';
export type ChargeFailureReason = 'cardDeclined' | 'insufficientFunds' | 'authenticationFailed' | 'expired' | 'canceled' | 'providerError';

export interface ChargeAmount {
  total: number;
  platformFee: number;
  artistShare: number;
  currency: string;
}

export interface Charge {
  id: Uuid;
  engagementId: Uuid;
  proposalId: Uuid;
  method: PaymentMethod;
  status: ChargeStatus;
  amount: ChargeAmount;
  /** Taxa aplicada nesta cobrança em pontos-base (1000 = 10%). */
  feeBasisPoints: number;
  /** Somente para o cliente; o artista recebe null. */
  pix: { copyPaste: string; expiresAt: Instant } | null;
  /** Somente para o cliente: bandeira e quatro últimos dígitos informados pelo provedor. */
  card: { brand: string; lastFourDigits: string } | null;
  failureReason: ChargeFailureReason | null;
  createdAt: Instant;
  paidAt: Instant | null;
}

export interface ChargeInput {
  engagementId: Uuid;
  proposalId: Uuid;
  method: PaymentMethod;
  /** Token do componente de tokenização; nunca o número do cartão. */
  cardToken: string | null;
}

export type CardTokenizationKind = 'pagarme' | 'simulated';

export interface PaymentsConfiguration {
  minimumAmount: number;
  maximumAmount: number;
  currency: string;
  feeBasisPoints: number;
  /** Módulo de tokenização do canal e chave pública do provedor (nunca a secreta). */
  cardTokenization: { kind: CardTokenizationKind; publicKey: string | null };
}

export type RecipientStatus = 'notStarted' | 'pending' | 'inReview' | 'active' | 'refused' | 'suspended';
export type DocumentType = 'cpf' | 'cnpj';

export interface Recipient {
  status: RecipientStatus;
  canReceive: boolean;
  documentType: DocumentType | null;
  bankAccount: { bank: string; lastFourDigits: string } | null;
  verificationUrl: string | null;
  verificationExpiresAt: Instant | null;
  updatedAt: Instant | null;
}

export interface RecipientAddress {
  street: string;
  number: string;
  complement: string | null;
  neighborhood: string;
  city: string;
  state: string;
  zipCode: string;
}

export interface RecipientRepresentative {
  name: string;
  document: string;
  email: string;
  phone: string;
  birthdate: LocalDate;
  monthlyIncome: number;
  occupation: string;
}

export interface RecipientBankAccount {
  holderName: string;
  bank: string;
  branch: string;
  branchDigit: string | null;
  account: string;
  accountDigit: string | null;
  type: 'checking' | 'savings';
}

export interface RecipientInput {
  documentType: DocumentType;
  document: string;
  name: string;
  tradingName: string | null;
  email: string;
  phone: string;
  birthdate: LocalDate | null;
  monthlyIncome: number | null;
  annualRevenue: number | null;
  occupation: string | null;
  address: RecipientAddress;
  representative: RecipientRepresentative | null;
  bankAccount: RecipientBankAccount;
}

export interface VerificationLink {
  verificationUrl: string;
  expiresAt: Instant;
}
