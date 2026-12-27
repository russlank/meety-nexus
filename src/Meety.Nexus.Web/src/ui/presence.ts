import { createContext, useContext } from 'react';

/** Who is known to be connected now: empty without presence or a connection. */
export const OnlineContext = createContext<ReadonlySet<string>>(new Set());

/** The people known to be connected now. */
export const useOnline = () => useContext(OnlineContext);
