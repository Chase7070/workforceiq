'use client';

import { useRouter } from 'next/navigation';
import { Form, Text, words } from '@/components/Form';
import Identity from '@/components/Identity';
import Shell from '@/components/Shell';
import { post } from '@/lib/api';

export default function Page() { return <Shell><Add /></Shell>; }

function Add() {
  const router = useRouter();
  return (
    <main>
      <h1>Add a customer</h1>
      <p className="soft" style={{ margin: '.7rem 0 1.8rem' }}>You can prepare a quote for them right after this.</p>
      <Form button="Add customer" submit={async (f, requestId) => {
        const { id } = await post<{ id: number }>('/customers', { requestId, name: words(f, 'name'), email: words(f, 'email'), phone: words(f, 'phone'), identityChecked: f.has('identity') });
        router.push(`/customers/${id}`);
      }}>
        <Text name="name" label="Full name" />
        <Text name="email" type="email" label="Email" />
        <Text name="phone" type="tel" label="Phone" />
        <Identity />
      </Form>
    </main>
  );
}
