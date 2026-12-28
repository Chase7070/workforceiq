import { useCallback, useEffect, useState } from 'react';
import { ApiError, get, post } from '@/lib/api';

/** Loads one record and sends changes to it. After a conflict it also reloads, so nobody acts on an old view. */
export function useRecord<T>(path: string, missing: string) {
  const [record, setRecord] = useState<T | null>(null);
  const [problem, setProblem] = useState('');
  const load = useCallback(async () => {
    try { setRecord(await get<T>(path)); setProblem(''); }
    catch (e) { setProblem((e as ApiError).status === 404 ? missing : (e as Error).message); setRecord(null); }
  }, [path, missing]);
  useEffect(() => { load(); }, [load]);
  const act = async (part: string, body: unknown) => {
    try { await post(path + part, body); }
    catch (e) { if ((e as ApiError).status === 409) load(); throw e; }
    await load();
  };
  return { record, problem, act, reload: load };
}
