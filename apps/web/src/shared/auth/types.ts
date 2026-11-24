/** The signed-in user as shown in the app (the API keeps the authoritative profile). */
export interface AuthUser {
  name: string;
  email: string;
}

/** Input of the development sign-in form. */
export interface DevSignInInput {
  email: string;
  name?: string;
}

/**
 * A sign-in method. `msal` signs in through Microsoft Entra External ID (redirect); `development` asks
 * the local API for a token in Development; `local` exchanges a one-time ticket from the desktop app.
 */
export interface AuthService {
  readonly kind: 'msal' | 'development' | 'local';
  /** Restores the session from storage (and completes a pending sign-in redirect or local ticket). */
  restore: () => Promise<AuthUser | null>;
  /** Signs in. MSAL leaves the page (redirect); development sign-in returns the user. */
  signIn: (input: {
    returnTo: string;
    dev?: DevSignInInput;
    ticket?: string;
  }) => Promise<AuthUser | null>;
  signOut: () => Promise<void>;
  /** A valid access token for the API, or null when the session is gone. */
  getToken: () => Promise<string | null>;
  /** Forgets a token the API rejected. */
  forget: () => void;
}
