/** Previous and next, shown only when there is more than one page. */
export default function Pages({ page, pages, go }: { page: number; pages: number; go: (page: number) => void }) {
  if (pages < 2) return null;
  return (
    <div className="row" style={{ marginTop: '1.4rem' }}>
      <button type="button" className="plain-button" disabled={page <= 1} onClick={() => go(page - 1)}>Previous</button>
      <span>Page {page} of {pages}</span>
      <button type="button" className="plain-button" disabled={page >= pages} onClick={() => go(page + 1)}>Next</button>
    </div>
  );
}
