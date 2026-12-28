import type { Metadata } from 'next';
import type { ReactNode } from 'react';
import './globals.css';

export const metadata: Metadata = { title: 'WorkforceIQ', description: 'Insurance work for a fictional New Zealand insurer.', icons: { icon: 'data:,' } };

export default function Layout({ children }: { children: ReactNode }) {
  return <html lang="en-NZ"><body>{children}</body></html>;
}
