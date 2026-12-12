import { initials } from './initials';

/** Pairs of background and text, readable in both themes. The letters come from the style sheet, so
 * that they are no part of the text of a row. */
const colours = [
  ['#28504d', '#b7f4df'],
  ['#514467', '#ead8ff'],
  ['#3c4d69', '#d4e5ff'],
  ['#5b443b', '#ffe0bf'],
  ['#3e515d', '#d6eef5'],
];

/** The same person always gets the same colour. */
function colourOf(id: string) {
  let sum = 0;
  for (const char of id) {
    sum = (sum * 31 + (char.codePointAt(0) ?? 0)) % 1_000_003;
  }
  return colours[sum % colours.length] ?? ['#28504d', '#b7f4df'];
}

export function Avatar({ id, name, large }: { id: string; name: string; large?: boolean }) {
  const [background, text] = colourOf(id);
  return (
    <span
      className={large ? 'avatar large' : 'avatar'}
      style={{ background, color: text }}
      data-initials={initials(name)}
      aria-hidden="true"
    />
  );
}
