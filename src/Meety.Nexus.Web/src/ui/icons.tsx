/** Line icons, 24 by 24, drawn in the colour of the text. */
const paths = {
  users: (
    <>
      <path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2" />
      <circle cx="9" cy="7" r="4" />
      <path d="M22 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75" />
    </>
  ),
  history: <path d="M3 12a9 9 0 1 0 3-6.7L3 8m0-5v5h5m4-1v5l3 2" />,
  devices: (
    <>
      <rect x="2" y="3" width="15" height="12" rx="2" />
      <path d="M7 21h5m-2.5-6v6" />
      <rect x="16" y="10" width="6" height="11" rx="1" />
    </>
  ),
  settings: (
    <path d="M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8zM10 2h4l.7 3 2 .9 2.7-1.6 2 3.4-2.3 2v2.6l2.3 2-2 3.5-2.7-1.6-2 .9-.7 3h-4l-.7-3-2-.9L4.6 18l-2-3.5 2.3-2V10L2.6 8l2-3.4 2.7 1.6 2-.9z" />
  ),
  sun: (
    <>
      <circle cx="12" cy="12" r="4" />
      <path d="M12 2v2m0 16v2M4.93 4.93l1.42 1.42m11.3 11.3 1.42 1.42M2 12h2m16 0h2M4.93 19.07l1.42-1.42m11.3-11.3 1.42-1.42" />
    </>
  ),
  moon: <path d="M20.9 13.35A9 9 0 0 1 10.65 3.1a9 9 0 1 0 10.25 10.25z" />,
  search: (
    <>
      <circle cx="10.5" cy="10.5" r="6.5" />
      <path d="m16 16 4 4" />
    </>
  ),
  audio: (
    <path d="M22 16.9v3a2 2 0 0 1-2.2 2A18 18 0 0 1 2.1 4.2 2 2 0 0 1 4.1 2h3a2 2 0 0 1 2 1.7l.5 3a2 2 0 0 1-.5 2l-1.3 1.3a14 14 0 0 0 6.2 6.2l1.3-1.3a2 2 0 0 1 2-.5l3 .5a2 2 0 0 1 1.7 2z" />
  ),
  video: (
    <>
      <rect x="2" y="5" width="14" height="14" rx="3" />
      <path d="m16 10 6-4v12l-6-4" />
    </>
  ),
  star: <path d="m12 3 2.8 5.7 6.2.9-4.5 4.4 1.1 6.2L12 17.3 6.4 20.2l1.1-6.2L3 9.6l6.2-.9z" />,
  outgoing: <path d="M7 17 17 7M7 7h10v10" />,
  incoming: <path d="M17 7 7 17M7 7v10h10" />,
  missed: <path d="m3 17 7-7 4 4 7-7M15 7h6v6M4 5l4 4m0-4L4 9" />,
  info: (
    <>
      <circle cx="12" cy="12" r="9" />
      <path d="M12 11v5m0-8h.01" />
    </>
  ),
  back: <path d="m15 6-6 6 6 6" />,
  external: <path d="M13 5h6v6m0-6-9 9M19 13v6H5V5h6" />,
};

export type IconName = keyof typeof paths;

export const Icon = ({ name }: { name: IconName }) => (
  <svg className="symbol" aria-hidden="true" viewBox="0 0 24 24">
    {paths[name]}
  </svg>
);
