'use client';

import Link from 'next/link';
import { usePathname } from 'next/navigation';

/** Links between two pages that belong together. */
export default function Tabs({ pages }: { pages: [string, string][] }) {
  const here = usePathname();
  return <nav className="tabs" aria-label="In this section">{pages.map(([path, name]) => <Link key={path} href={path} aria-current={here === path ? 'page' : undefined}>{name}</Link>)}</nav>;
}
