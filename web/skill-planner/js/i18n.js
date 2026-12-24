// The page uses the app's texts: the German text is the key, English comes from the app's own table.
let english = {}, language = 'en';
export const missing = new Set();

export const useTexts = texts => { english = texts; };
export const getLanguage = () => language;
export const setLanguage = value => { language = value === 'de' ? 'de' : 'en'; };
export function T(text) {
    if (language === 'de') return text;
    if (english[text] === undefined) missing.add(text);
    return english[text] ?? text;
}
export const F = (text, ...values) => T(text).replace(/\{(\d)\}/g, (_, i) => values[i]);
/** Names of the game catalog are stored as [German, English]. */
export const L = names => names[language === 'de' ? 0 : 1];
export const N = (value, options) => value.toLocaleString(language, options);
