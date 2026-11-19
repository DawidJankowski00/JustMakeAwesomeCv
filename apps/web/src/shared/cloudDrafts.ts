/** IndexedDB key of the unsaved edits of a CV of the account (kept until they are saved). */
export const cloudDraftKey = (cvId: string) => `jmac:cv:draft:${cvId}`;
