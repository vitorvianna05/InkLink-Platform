import { useQuery, useQueryClient } from '@tanstack/react-query';
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import type { ArtistCalendarContext, Profile } from '@/shared/api/contracts';
import { ApiError, getJson, onSessionExpired, resetCsrfToken } from '@/shared/api/http';
import { browser } from '@/shared/lib/browser';
import { confirmationPath, safeDestination } from './destination';

export interface Session {
  name: string | null;
  profile: Profile;
  /** Função Artist confirmada pelo backend (não há troca de personagens). */
  isArtist: boolean;
  /** Role Admin interno concedido pela operação Identity. */
  isAdmin: boolean;
  artistTimeZone: string | null;
  /** Conta do cadastro ainda sem confirmação de e-mail, celular e termos (decisão 0020). */
  pending: boolean;
}

type Status = 'loading' | 'anonymous' | 'authenticated' | 'error';

interface SessionContextValue {
  status: Status;
  session: Session | null;
  expired: boolean;
  /** Novo login em janela própria (sessão expirada), preservando a página e formulários. */
  signingIn: boolean;
  popupBlocked: boolean;
  /** Login por redirecionamento de página inteira; volta ao destino (padrão: endereço atual) autenticado. */
  signIn: (destination?: string) => void;
  /** Cadastro na página do provedor (prompt=create); volta à confirmação do cadastro com o destino. */
  register: (destination?: string) => void;
  reauthenticate: () => void;
  signOut: () => Promise<void>;
  dismissExpired: () => void;
  retry: () => void;
}

const SessionContext = createContext<SessionContextValue | null>(null);

/** Consulta a sessão do BFF sem disparar o aviso de expiração (visitantes recebem 401). */
async function readBffSession(): Promise<{ authenticated: boolean; name: string | null } | null> {
  const response = await fetch('/bff/session', { credentials: 'same-origin', headers: { Accept: 'application/json' } });
  if (response.status === 401) return null;
  if (!response.ok) throw new ApiError({ status: response.status, code: `http.${response.status}` });
  return (await response.json()) as { authenticated: boolean; name: string | null };
}

async function loadSession(): Promise<Session | null> {
  const bff = await readBffSession();
  if (!bff?.authenticated) return null;
  // O primeiro GET do perfil vincula a identidade federada e provisiona a função Client.
  let profile: Profile;
  try {
    profile = await getJson<Profile>('/api/v1/profiles/me');
  } catch (error) {
    // Conta criada pelo cadastro e ainda não confirmada: as áreas privadas levam à confirmação (decisão 0020).
    if (error instanceof ApiError && error.status === 403 && error.code === 'account.confirmation_required') {
      return { name: bff.name, profile: { id: '', displayName: bff.name ?? 'Nova conta', roles: [] }, isArtist: false, isAdmin: false, artistTimeZone: null, pending: true };
    }
    throw error;
  }
  let isArtist = false;
  let artistTimeZone: string | null = null;
  try {
    const context = await getJson<ArtistCalendarContext>('/api/v1/scheduling/artist-context');
    isArtist = true;
    artistTimeZone = context.timeZoneId;
  } catch (error) {
    if (!(error instanceof ApiError) || error.status !== 403) throw error;
  }
  return { name: bff.name, profile, isArtist, isAdmin: profile.roles?.includes('Admin') ?? false, artistTimeZone, pending: false };
}

const POLL_MS = 1500;
const LOGIN_TIMEOUT_MS = 5 * 60 * 1000;

export function SessionProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const query = useQuery({ queryKey: ['session'], queryFn: loadSession, staleTime: 60_000, retry: false });
  const [expired, setExpired] = useState(false);
  const [signingIn, setSigningIn] = useState(false);
  const [popupBlocked, setPopupBlocked] = useState(false);
  const timer = useRef<number | null>(null);
  const authenticated = query.data != null;

  useEffect(
    () =>
      onSessionExpired(() => {
        if (authenticated) setExpired(true);
      }),
    [authenticated],
  );

  useEffect(() => () => {
    if (timer.current) window.clearInterval(timer.current);
  }, []);

  const completeSignIn = useCallback(async () => {
    resetCsrfToken();
    setExpired(false);
    setSigningIn(false);
    // Recarrega a sessão em segundo plano, sem voltar ao estado "carregando": as páginas protegidas
    // continuam montadas e o formulário em edição é preservado após o novo login (decisão 0016).
    await queryClient.refetchQueries({ queryKey: ['session'] });
    await queryClient.invalidateQueries();
  }, [queryClient]);

  const signIn = useCallback((destination?: string) => {
    // Decisão 0017 (revisada): o BFF conclui o OIDC e devolve o navegador ao website no destino validado.
    const target = safeDestination(destination ?? `${window.location.pathname}${window.location.search}${window.location.hash}`);
    browser.assign(`/bff/login?returnUrl=${encodeURIComponent(target)}`);
  }, []);

  const register = useCallback((destination?: string) => {
    const target = safeDestination(destination ?? `${window.location.pathname}${window.location.search}${window.location.hash}`);
    browser.assign(`/bff/register?returnUrl=${encodeURIComponent(confirmationPath(target))}`);
  }, []);

  const reauthenticate = useCallback(() => {
    // Sessão expirada durante o uso: o novo login acontece em janela própria para preservar a página
    // e os formulários; esta aba detecta a nova sessão consultando /bff/session.
    const popup = window.open('/bff/login', 'inklink-login', 'popup,width=520,height=720');
    if (!popup) {
      setPopupBlocked(true);
      return;
    }
    setPopupBlocked(false);
    setSigningIn(true);
    const started = Date.now();
    if (timer.current) window.clearInterval(timer.current);
    timer.current = window.setInterval(async () => {
      const stop = () => {
        if (timer.current) window.clearInterval(timer.current);
        timer.current = null;
      };
      if (Date.now() - started > LOGIN_TIMEOUT_MS) {
        stop();
        if (!popup.closed) popup.close();
        setSigningIn(false);
        return;
      }
      try {
        const session = await readBffSession();
        if (session?.authenticated) {
          stop();
          if (!popup.closed) popup.close();
          await completeSignIn();
          return;
        }
      } catch {
        // Falha transitória: a próxima verificação tenta novamente.
      }
      if (popup.closed) {
        stop();
        setSigningIn(false);
      }
    }, POLL_MS);
  }, [completeSignIn]);

  const signOut = useCallback(async () => {
    try {
      const token = await fetch('/bff/antiforgery', { credentials: 'same-origin' }).then((r) =>
        r.ok ? (r.json() as Promise<{ requestToken: string }>) : null,
      );
      if (token) {
        // O BFF remove o ticket da sessão antes de redirecionar ao provedor; o redirecionamento
        // externo não é seguido pela aplicação.
        await fetch('/bff/logout', {
          method: 'POST',
          credentials: 'same-origin',
          redirect: 'manual',
          headers: { 'X-CSRF-TOKEN': token.requestToken },
        });
      }
    } finally {
      resetCsrfToken();
      setExpired(false);
      // Atualiza a sessão observada antes de descartar o restante do cache: limpar tudo primeiro
      // desliga o observador da consulta antiga e manteria a identidade anterior na tela.
      queryClient.setQueryData(['session'], null);
      queryClient.removeQueries({ predicate: (query) => query.queryKey[0] !== 'session' });
    }
  }, [queryClient]);

  const value = useMemo<SessionContextValue>(() => {
    const status: Status = query.isPending ? 'loading' : query.isLoadingError ? 'error' : authenticated ? 'authenticated' : 'anonymous';
    return {
      status,
      session: query.data ?? null,
      expired,
      signingIn,
      popupBlocked,
      signIn,
      register,
      reauthenticate,
      signOut,
      dismissExpired: () => setExpired(false),
      retry: () => void query.refetch(),
    };
  }, [query, authenticated, expired, signingIn, popupBlocked, signIn, register, reauthenticate, signOut]);

  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

export function useSession(): SessionContextValue {
  const value = useContext(SessionContext);
  if (!value) throw new Error('useSession requer SessionProvider.');
  return value;
}
