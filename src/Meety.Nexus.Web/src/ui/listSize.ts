import type { SidebarSize } from '@meety-labs/ui';

/** The width of the conversation list and whether it is folded: kept on this device. */
const key = 'nexus.listsize';

export function readListSize(): SidebarSize | undefined {
  try {
    const kept = JSON.parse(localStorage.getItem(key) ?? 'null') as Partial<SidebarSize> | null;
    return typeof kept?.width === 'number' && typeof kept.folded === 'boolean'
      ? { width: kept.width, folded: kept.folded }
      : undefined;
  } catch {
    return undefined;
  }
}

export function keepListSize(size: SidebarSize) {
  try {
    localStorage.setItem(key, JSON.stringify(size));
  } catch {
    // Then it lasts until the page is closed.
  }
}
