/*
 * Persian calendar adapter for the native Moment-based date/time picker.
 * Calendar conversion uses the browser's Intl Persian calendar. Moment values remain Gregorian.
 */
(function (namespace) {
    'use strict';

    const millisecondsPerDay = 86400000;
    const tokens = /\[[^\]]*\]|\\.|YYYY|YY|Y|MMMM|MMM|MM|M|DD|D|dddd|ddd|dd|d|HH|H|hh|h|mm|m|ss|s|SSS|SS|S|A|a|ZZ|Z|./gu;
    const dateTokens = new Set(['YYYY', 'YY', 'Y', 'MMMM', 'MMM', 'MM', 'M', 'DD', 'D']);
    let formatter;
    try {
        formatter = new Intl.DateTimeFormat('en-US-u-ca-persian-nu-latn', {
            year: 'numeric', month: 'numeric', day: 'numeric', timeZone: 'UTC'
        });
        if (formatter.resolvedOptions().calendar !== 'persian') formatter = null;
    }
    catch {
        formatter = null;
    }

    function utcDate(year, month, day) {
        const value = new Date(0);
        value.setUTCFullYear(year, month - 1, day);
        return value;
    }

    function partsFromDate(date) {
        const result = {};
        for (const part of formatter.formatToParts(date)) {
            if (part.type === 'year' || part.type === 'month' || part.type === 'day') {
                result[part.type] = Number(part.value);
            }
        }
        return result;
    }

    function parts(value) {
        return partsFromDate(utcDate(value.year(), value.month() + 1, value.date()));
    }

    function key(year, month, day) {
        return year * 10000 + month * 100 + day;
    }

    // A Persian year begins in March of Gregorian year + 621. Binary search
    // the containing Gregorian interval; matching all three fields rejects
    // nonexistent days rather than rolling them into the next month.
    function toGregorian(year, month, day) {
        if (![year, month, day].every(Number.isInteger) ||
            year < 1 || year > 9378 || month < 1 || month > 12 || day < 1 || day > 31) return null;

        const target = key(year, month, day);
        let low = Math.floor(utcDate(year + 621, 1, 1).getTime() / millisecondsPerDay);
        let high = Math.floor(utcDate(year + 623, 1, 1).getTime() / millisecondsPerDay);
        while (low <= high) {
            const middle = Math.floor((low + high) / 2);
            const date = new Date(middle * millisecondsPerDay);
            const p = partsFromDate(date);
            const current = key(p.year, p.month, p.day);
            if (current === target) return date.getUTCFullYear() <= 9999 ? date : null;
            if (current < target) low = middle + 1;
            else high = middle - 1;
        }
        return null;
    }

    function set(value, year, month, day, clamp = false) {
        let date = toGregorian(year, month, day);
        while (clamp && !date && day > 28) date = toGregorian(year, month, --day);
        if (!date) return moment.invalid().locale(value.locale());

        // Reset day first to avoid Moment's Gregorian month-overflow rules.
        return value.clone().date(1).year(date.getUTCFullYear())
            .month(date.getUTCMonth()).date(date.getUTCDate());
    }

    function startOf(value, unit) {
        const p = parts(value);
        return set(value, p.year, unit === 'y' ? 1 : p.month, 1).startOf('day');
    }

    function add(value, amount, unit) {
        if (unit !== 'M' && unit !== 'y') return value.clone().add(amount, unit);
        const p = parts(value);
        const total = p.year * 12 + p.month - 1 + amount * (unit === 'y' ? 12 : 1);
        return set(value, Math.floor(total / 12), total % 12 + 1, p.day, true);
    }

    function compare(value, other, unit) {
        const a = parts(value), b = parts(other);
        return unit === 'y' ? a.year - b.year : (a.year - b.year) * 12 + a.month - b.month;
    }

    function normalizeDigits(value) {
        return value.replace(/[۰-۹٠-٩]/g, digit => String(digit.charCodeAt(0) -
            (digit >= '۰' ? 0x06f0 : 0x0660)));
    }

    function expand(format, locale) {
        const data = moment.localeData(locale);
        return format.replace(/\[[^\]]*\]|\\.|LTS|LT|LL?L?L?|l{1,4}/g,
            token => data.longDateFormat(token) || token);
    }

    function monthNames(short) {
        const months = namespace.globalization?.culture?.dateTimeFormat?.months;
        if (months) return (short ? months.namesAbbr : months.names).slice(0, 12);
        const localized = new Intl.DateTimeFormat('fa-IR-u-ca-persian', {
            month: short ? 'short' : 'long', timeZone: 'UTC'
        });
        return Array.from({ length: 12 }, (_, i) => localized.format(toGregorian(1400, i + 1, 1)));
    }

    const pad = (value, length = 2) => String(value).padStart(length, '0');

    function format(value, pattern) {
        if (!value.isValid()) return value.format(pattern);
        const p = parts(value);
        const replacements = {
            YYYY: pad(p.year, 4), YY: pad(p.year % 100), Y: p.year,
            M: p.month, MM: pad(p.month), D: p.day, DD: pad(p.day)
        };
        const expanded = expand(pattern, value.locale());
        const converted = expanded.replace(tokens, token => {
            if (token === 'MMMM' || token === 'MMM') return '[' + monthNames(token === 'MMM')[p.month - 1] + ']';
            return Object.hasOwn(replacements, token) ? '[' + replacements[token] + ']' : token;
        });
        // ASP.NET form binding expects ASCII digits even in the Persian culture.
        return normalizeDigits(value.format(converted));
    }

    const escapeRegex = value => value.replace(/[.*+?^\x24{}()|[\]\\]/g, '\\$&');

    function capturePattern(token) {
        if (token === 'YYYY' || token === 'Y') return '\\d{1,4}';
        if (token === 'YY') return '\\d{2}';
        if (/^(M{1,2}|D{1,2}|H{1,2}|h{1,2}|m{1,2}|s{1,2}|d)$/.test(token)) return '\\d{1,2}';
        if (/^S{1,3}$/.test(token)) return '\\d{1,3}';
        if (/^(MMMM|MMM|dddd|ddd|dd|A|a|ZZ|Z)$/.test(token)) return '.+?';
        return null;
    }

    function readDateFields(entries, match) {
        let index = 1;
        const now = parts(moment());
        let year = now.year, month = 1, day = 1;
        let hasYear = false, hasMonth = false, hasDay = false;
        for (const entry of entries) {
            if (!entry.capture) continue;
            const value = entry.value = match[index++];
            switch (entry.token) {
                case 'YYYY': case 'Y':
                    year = Number(value); hasYear = true; break;
                case 'YY': {
                    const max = namespace.globalization?.culture?.dateTimeFormat?.twoDigitYearMax || 1410;
                    year = Math.floor(max / 100) * 100 + Number(value);
                    if (year > max) year -= 100;
                    hasYear = true;
                    break;
                }
                case 'M': case 'MM':
                    month = Number(value); hasMonth = true; break;
                case 'MMM': case 'MMMM':
                    month = monthNames(entry.token === 'MMM').indexOf(value) + 1;
                    hasMonth = true; break;
                case 'D': case 'DD':
                    day = Number(value); hasDay = true; break;
            }
        }
        return { year, month, day, hasYear, hasMonth, hasDay };
    }

    function parseOne(text, pattern, locale) {
        const expanded = expand(pattern, locale);
        const fields = expanded.match(tokens) || [];
        if (!fields.some(token => dateTokens.has(token))) return moment(text, expanded, locale, true);

        let regex = '^';
        const entries = fields.map(token => {
            const capture = capturePattern(token);
            if (capture) {
                regex += '(' + capture + ')';
                return { token, capture: true };
            }
            const literal = token.startsWith('[') ? token.slice(1, -1) :
                token.startsWith('\\') ? token.slice(1) : token;
            regex += /^\s+$/.test(literal) ? '\\s+' : escapeRegex(literal);
            return { token, literal };
        });
        const match = new RegExp(regex + '$', 'u').exec(text);
        if (!match) return moment.invalid();

        const { year, month, day, hasYear, hasMonth, hasDay } = readDateFields(entries, match);

        const gregorian = toGregorian(year, month, day);
        if (!gregorian) return moment.invalid();
        const y = pad(gregorian.getUTCFullYear(), 4);
        const m = pad(gregorian.getUTCMonth() + 1);
        const d = pad(gregorian.getUTCDate());

        // Rebuild an ordinary Gregorian Moment input, retaining time, weekday,
        // meridiem and literal tokens. Moment validates the time components.
        let input = '', converted = '';
        for (const entry of entries) {
            switch (entry.token) {
                case 'YYYY': case 'YY': case 'Y':
                    input += y; converted += 'YYYY'; break;
                case 'MMMM': case 'MMM': case 'MM': case 'M':
                    input += m; converted += 'MM'; break;
                case 'DD': case 'D':
                    input += d; converted += 'DD'; break;
                default:
                    input += entry.capture ? entry.value : entry.literal;
                    converted += entry.token;
                    break;
            }
        }
        if (!hasYear) { input += ' ' + y; converted += ' YYYY'; }
        if (!hasMonth) { input += ' ' + m; converted += ' MM'; }
        if (!hasDay) { input += ' ' + d; converted += ' DD'; }
        return moment(input, converted, locale, true);
    }

    function parse(value, formats, locale) {
        if (moment.isMoment(value)) return value.clone();
        if (typeof value !== 'string') return moment(value);
        const text = normalizeDigits(value.trim());
        const candidates = Array.isArray(formats) ? formats.slice() : [formats || 'L'];
        if (candidates.includes('L LT') || candidates.includes(expand('L LT', locale))) candidates.push('L LTS');
        for (const pattern of candidates) {
            const candidate = parseOne(text, pattern, locale);
            if (candidate.isValid()) return candidate;
        }
        return moment.invalid().locale(locale);
    }

    namespace.persianCalendar = { available: !!formatter, parts, toGregorian, set, startOf, add, compare, format, parse };
})(window.BonakMarket = window.BonakMarket || {});
