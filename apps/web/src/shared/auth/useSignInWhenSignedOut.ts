import { useRouter } from '@tanstack/react-router';
import { useEffect } from 'react';
import { useAuth } from './index';

/**
 * On pages of the account: when the session ends while the page is open (expired or rejected token,
 * sign-out), go to the sign-in page and come back to this page afterwards.
 */
export function useSignInWhenSignedOut(): void {
  const status = useAuth((s) => s.status);
  const router = useRouter();

  useEffect(() => {
    if (status === 'signedOut') {
      const { href } = router.state.location;
      void router.navigate({ to: '/signin', search: { redirect: href }, replace: true });
    }
  }, [status, router]);
}
