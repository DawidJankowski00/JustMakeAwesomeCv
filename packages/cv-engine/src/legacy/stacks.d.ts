export interface StackPreset {
  id: string;
  name: string;
  /** Skill category key (translated through "cat.<key>") → skills. */
  groups: Record<string, string[]>;
  /** Short list inserted into a job's or project's tech stack field. */
  tech: string;
}

export const stacks: StackPreset[];
