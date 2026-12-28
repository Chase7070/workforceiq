import { Check } from './Form';

/** Customer Service confirms this before discussing or changing anything. Only the outcome is recorded. */
export default function Identity() {
  return <Check name="identity" label="I checked who I am speaking to, using the approved identity check." />;
}
