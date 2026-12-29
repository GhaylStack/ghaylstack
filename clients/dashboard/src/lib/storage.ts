export function read(key: string, temporary = false): string | null {
  try { return (temporary ? sessionStorage : localStorage).getItem(key); }
  catch { return null; }
}
export function write(key: string, value: string | null, temporary = false) {
  try {
    const storage = temporary ? sessionStorage : localStorage;
    if (value === null) storage.removeItem(key);
    else storage.setItem(key, value);
    return true;
  } catch { return false; }
}
