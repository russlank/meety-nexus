/** At most two letters, from the first words of a name that have one. "Russlan (2)" gives "R". */
export const initials = (name: string) =>
  name
    .split(/\s+/)
    .map((word) => word.match(/\p{L}/u)?.[0])
    .filter((letter) => letter !== undefined)
    .slice(0, 2)
    .map((letter) => letter.toUpperCase())
    .join('') || '?';
