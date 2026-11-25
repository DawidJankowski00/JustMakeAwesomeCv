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
 * A sign-in method. `local` exchanges a one-time ticket from the desktop app; `development` asks
 * the local API for a token in Development.
 */
export interface AuthService {
  readonly kind: 'development' | 'local';
  /** Restores the session from storage (and completes a pending local ticket). */
  restore: () => Promise<AuthUser | null>;
  /** Signs in with development credentials or a one-time local ticket. */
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
