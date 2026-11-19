import type { CvState, Translate } from '../model';

export interface CvTemplate {
  label: string;
  desc: string;
  /** Static HTML of the miniature shown in the style picker. */
  thumb: string;
  badge?: string;
  render: (data: CvState) => string;
}

export function createTemplates(t: Translate): {
  templates: Record<string, CvTemplate>;
  parts: { additional: (data: CvState, templateId: string) => string };
};
