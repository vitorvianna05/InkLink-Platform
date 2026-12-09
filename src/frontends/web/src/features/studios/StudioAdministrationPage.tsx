import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { RequireAdmin } from '@/features/session/guards';
import { useArtistSearch, type SearchCriteria } from '@/features/catalog/api';
import { getJson, request } from '@/shared/api/http';
import { PageHeading } from '@/shared/ui/PageHeading';
import { describeError, EmptyState, ErrorState, Loading } from '@/shared/ui/States';

interface AdminStudio { id: string; name: string; artistIds: string[] }
const studiosKey = ['admin', 'studios'] as const;

function AdministrationContent() {
  const queryClient = useQueryClient();
  const [name, setName] = useState('');
  const [search, setSearch] = useState('');
  const criteria: SearchCriteria | null = search.trim().length >= 2
    ? { term: search.trim(), style: '', city: '', maxPrice: '' }
    : null;
  const studios = useQuery({ queryKey: studiosKey, queryFn: ({ signal }) => getJson<AdminStudio[]>('/api/v2/admin/studios', { signal }) });
  const artists = useArtistSearch(criteria);
  const refresh = () => queryClient.invalidateQueries({ queryKey: studiosKey });
  const create = useMutation({ mutationFn: (studioName: string) => request<AdminStudio>('/api/v2/admin/studios', { method: 'POST', body: { name: studioName } }), onSuccess: () => { setName(''); void refresh(); } });
  const rename = useMutation({ mutationFn: ({ id, name: studioName }: { id: string; name: string }) => request(`/api/v2/admin/studios/${id}`, { method: 'PUT', body: { name: studioName } }), onSuccess: () => void refresh() });
  const associate = useMutation({ mutationFn: ({ studioId, artistId }: { studioId: string; artistId: string }) => request(`/api/v2/admin/studios/${studioId}/artists/${artistId}`, { method: 'PUT' }), onSuccess: () => void refresh() });
  const disassociate = useMutation({ mutationFn: ({ studioId, artistId }: { studioId: string; artistId: string }) => request(`/api/v2/admin/studios/${studioId}/artists/${artistId}`, { method: 'DELETE' }), onSuccess: () => void refresh() });

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const normalized = name.trim();
    if (normalized) create.mutate(normalized);
  }

  if (studios.isPending) return <Loading label="Carregando estúdios…" />;
  if (studios.isLoadingError) return <ErrorState error={studios.error} onRetry={() => void studios.refetch()} />;
  const cards = artists.data?.pages.flatMap((page) => page.items) ?? [];
  const mutationError = create.error ?? rename.error ?? associate.error ?? disassociate.error;

  return (
    <>
      <PageHeading eyebrow="ADMINISTRAÇÃO" title="Estúdios">Cadastre estúdios públicos e gerencie os vínculos com perfis de artistas.</PageHeading>
      <form className="form-card" onSubmit={submit}>
        <h2>Novo estúdio</h2>
        <label className="field"><span>Nome público</span><input maxLength={160} value={name} onChange={(event) => setName(event.target.value)} required /></label>
        <button className="button red" type="submit" disabled={create.isPending || !name.trim()}>{create.isPending ? 'Salvando…' : 'Criar estúdio'}</button>
      </form>
      {mutationError && <p className="notice error" role="alert">{describeError(mutationError).title}</p>}
      <section aria-labelledby="studios-heading" style={{ marginTop: 32 }}>
        <h2 id="studios-heading">Estúdios cadastrados</h2>
        {studios.data.length === 0 ? <EmptyState title="Nenhum estúdio cadastrado." /> : (
          <div className="stack">
            {studios.data.map((studio) => (
              <article className="form-card" key={studio.id}>
                <form className="row" onSubmit={(event) => { event.preventDefault(); const value = new FormData(event.currentTarget).get('name')?.toString().trim(); if (value) rename.mutate({ id: studio.id, name: value }); }}>
                  <label className="field" style={{ flex: 1 }}><span>Nome do estúdio</span><input name="name" maxLength={160} defaultValue={studio.name} required /></label>
                  <button className="button outline" type="submit" disabled={rename.isPending}>Renomear</button>
                </form>
                <p className="muted">Vínculos públicos ({studio.artistIds.length})</p>
                {studio.artistIds.length > 0 && <ul>{studio.artistIds.map((artistId) => <li key={artistId}><code>{artistId}</code> <button type="button" className="text-button red" onClick={() => disassociate.mutate({ studioId: studio.id, artistId })}>Remover vínculo</button></li>)}</ul>}
                <label className="field"><span>Buscar artista para associar</span><input value={search} onChange={(event) => setSearch(event.target.value)} placeholder="Nome do artista" /></label>
                {artists.isLoadingError && <p className="notice error" role="alert">Não foi possível pesquisar artistas.</p>}
                {cards.filter((artist) => !studio.artistIds.includes(artist.id)).map((artist) => (
                  <div className="row" key={artist.id} style={{ justifyContent: 'space-between' }}>
                    <span>{artist.name} <small className="muted">{artist.id}</small></span>
                    <button type="button" className="button outline" disabled={associate.isPending} onClick={() => associate.mutate({ studioId: studio.id, artistId: artist.id })}>Associar</button>
                  </div>
                ))}
              </article>
            ))}
          </div>
        )}
      </section>
    </>
  );
}

export function StudioAdministrationPage() {
  return <RequireAdmin>{() => <AdministrationContent />}</RequireAdmin>;
}
