import type { AttachmentKind } from '@meety-labs/ui';
import type { Attachment } from '../app';

const archives = [
  'zip',
  'x-7z-compressed',
  'x-rar-compressed',
  'vnd.rar',
  'gzip',
  'x-tar',
  'x-bzip2',
];

const spreadsheets = ['csv', 'vnd.ms-excel', 'vnd.oasis.opendocument.spreadsheet'];
const presentations = ['vnd.ms-powerpoint', 'vnd.oasis.opendocument.presentation'];

/** For the icon of a file: by the language the server found in a text file, else by its type. */
export function kindOf(contentType: string, language?: string | null): AttachmentKind {
  const [group = '', subtype = ''] = contentType.split('/');
  if (group === 'image' || group === 'video' || group === 'audio') return group;
  if (archives.includes(subtype)) return 'archive';
  if (subtype === 'pdf') return 'pdf';
  if (spreadsheets.includes(subtype) || subtype.includes('spreadsheetml')) return 'spreadsheet';
  if (presentations.includes(subtype) || subtype.includes('presentationml')) return 'presentation';
  if (language) return language === 'text' ? 'text' : 'code';
  if (
    group === 'text' ||
    subtype.startsWith('msword') ||
    subtype.startsWith('vnd.ms-') ||
    subtype.startsWith('vnd.openxmlformats') ||
    subtype.startsWith('vnd.oasis.opendocument')
  ) {
    return 'document';
  }
  return 'file';
}

/** The largest text file shown as code; larger ones are only downloaded. */
export const largestShownText = 512 * 1024;

/** Whether the file is text that can be shown as code here. */
export const shownAsCode = ({ language, size, available }: Attachment) =>
  !!language && available && size <= largestShownText;

/** How the viewer shows a file, if the server lets the browser show it; else it is only downloaded. */
export function viewedAs({ contentType, inline, available }: Attachment) {
  if (!inline || !available) return null;
  const kind = kindOf(contentType);
  return kind === 'image' || kind === 'video' || kind === 'audio' ? kind : null;
}
