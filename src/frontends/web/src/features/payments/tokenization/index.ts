// Módulo de tokenização do cartão no website (decisão 0022, "Portabilidade para o Stripe"): o restante
// das telas usa somente a API do Payments e recebe daqui apenas o token. O componente é escolhido por
// `configuration.cardTokenization.kind` (pagarme ou, em Development e Testing, simulated), com a chave
// pública recebida da configuração do canal — nunca embutida no build.
export { CardTokenForm, type CardTokenization } from './CardTokenForm';
