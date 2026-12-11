const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');
const webroot = path.resolve(__dirname, '../../../../src/BonakMarket.Web/wwwroot');
const moment = require(path.join(webroot, 'lib/moment/moment.js'));
const source = name => fs.readFileSync(path.join(webroot, 'js', name), 'utf8');

const months = ['فروردین', 'اردیبهشت', 'خرداد', 'تیر', 'مرداد', 'شهریور',
    'مهر', 'آبان', 'آذر', 'دی', 'بهمن', 'اسفند'];

moment.defineLocale('glob', {
    parentLocale: 'en',
    longDateFormat: { L: 'YYYY/M/D', LT: 'H:mm', LTS: 'H:mm:ss' },
    week: { dow: 6, doy: 4 }
});

class Element {
    constructor(tag = 'div') {
        this.tag = tag;
        this.className = '';
        this.children = [];
        this.dataset = {};
        this.style = {};
        this.value = '';
        const classes = new Set();
        this.classList = {
            contains: name => classes.has(name) || this.className.split(' ').includes(name),
            add: name => classes.add(name),
            remove: name => classes.delete(name),
            toggle: (name, value) => value ? classes.add(name) : classes.delete(name)
        };
    }
    append(...children) { this.children.push(...children); }
    replaceChildren(...children) { this.children = children; }
    setAttribute(key, value) {
        if (key.startsWith('data-')) this.dataset[key.slice(5)] = value;
        else this[key] = value;
    }
    matches(selector) { return selector === 'input' && this.tag === 'input'; }
    querySelector(selector) { return selector === 'input' ? this.children.find(x => x.tag === 'input') : null; }
    addEventListener() {}
    dispatchEvent() {}
    contains(target) { return this === target || this.children.some(child => child.contains(target)); }
    closest(selector) { return selector === '[data-action]' && this.dataset.action ? this : null; }
}

function all(element, predicate) {
    return (predicate(element) ? [element] : []).concat(element.children.flatMap(child => all(child, predicate)));
}

function fixture(persian = true) {
    const window = { BonakMarket: {}, moment, Res: { 'Common.DatePicker.NextMonth': 'ماه بعد' }, addEventListener() {} };
    const document = { createElement: tag => new Element(tag), addEventListener() {} };
    const ns = window.BonakMarket;
    new Function('BonakMarket', 'jQuery', 'moment', source('bonakmarket.globalization.js'))(ns, {}, moment);
    Object.assign(ns.globalization.culture.dateTimeFormat, {
        persianCalendar: persian, twoDigitYearMax: 1410,
        months: { names: months, namesAbbr: months },
        patterns: { d: 'yyyy/M/d', G: 'yyyy/M/d H:mm:ss' }
    });
    new Function('window', 'moment', source('bonakmarket.persian-calendar.js'))(window, moment);
    new Function('window', 'document', 'Element', 'moment', 'AbortController', 'CustomEvent', 'Event',
        source('bonakmarket.datetimepicker.js'))(window, document, Element, moment,
        class { signal = {}; }, class {}, class {});
    const createPicker = (text, format = 'L', options = {}) => {
        const group = new Element();
        const input = new Element('input');
        input.value = text;
        group.append(input);
        return new ns.DateTimePicker(group, {
            locale: persian ? 'glob' : 'en', format, animation: false, useCurrent: false, ...options
        });
    };
    return { calendar: ns.persianCalendar, g: ns.globalization, createPicker };
}

test('Persian Nowruz and leap day round-trip without changing the underlying Gregorian date', () => {
    const { calendar } = fixture();
    const date = moment('2026-03-21T12:34:56').locale('glob');
    assert.equal(calendar.format(date, 'L LTS'), '1405/1/1 12:34:56');
    assert.equal(calendar.parse('1403/12/30', 'L', 'glob').format('YYYY-MM-DD'), '2025-03-20');
    assert.equal(calendar.parse('1404/12/30', 'L', 'glob').isValid(), false);
    assert.equal(calendar.parse('1405/7/31', 'L', 'glob').isValid(), false);
    assert.equal(calendar.parse('1405/1/31', 'L', 'glob').format('YYYY-MM-DD'), '2026-04-20');
});

test('native form parser accepts Persian and Arabic digits and validates time', () => {
    const { g, calendar } = fixture();
    moment.locale('glob');
    assert.equal(g.parseDate('۱۴۰۵/۱/۱ ۱۲:۳۴', 'L LT', true).format('YYYY-MM-DD HH:mm'), '2026-03-21 12:34');
    assert.equal(calendar.parse('١٤٠٥/١/١', 'L', 'glob').format('YYYY-MM-DD'), '2026-03-21');
    assert.equal(calendar.parse('1405/1/1 12:34:56', 'L LT', 'glob').format('YYYY-MM-DD HH:mm:ss'), '2026-03-21 12:34:56');
    assert.equal(calendar.parse('1405/1/1 25:99', 'L LT', 'glob').isValid(), false);
    assert.equal(g.formatDate('2026-03-21T12:34:56'), '1405/1/1 12:34:56');
});

test('Persian named months, two-digit years and date-only formats retain Gregorian values', () => {
    const { calendar } = fixture();
    assert.equal(calendar.parse('1 فروردین 1405', 'D MMMM YYYY', 'glob').format('YYYY-MM-DD'), '2026-03-21');
    assert.equal(calendar.parse('05/1/1', 'YY/M/D', 'glob').format('YYYY-MM-DD'), '2026-03-21');
    assert.equal(calendar.parse('1405/1', 'YYYY/M', 'glob').format('YYYY-MM-DD'), '2026-03-21');
    assert.equal(calendar.parse('1 نامعتبر 1405', 'D MMMM YYYY', 'glob').isValid(), false);
});

test('native picker opens the correct Persian month, identifies days and uses localized tooltips', () => {
    const { createPicker } = fixture();
    const picker = createPicker('1405/1/1');
    assert.equal(picker.date().format('YYYY-MM-DD'), '2026-03-21');
    assert.equal(picker.input.value, '1405/1/1');
    const template = picker._dateTemplate();
    const days = all(template, x => x.dataset.action === 'selectDay');
    assert.equal(days.length, 42);
    const first = days.find(x => x.dataset.day === '2026-03-21');
    assert.equal(first.children[0].textContent, 1);
    assert.equal(first.classList.contains('active'), true);
    assert.equal(days.find(x => x.dataset.day === '2026-04-20').children[0].textContent, 31);
    assert.equal(days.find(x => x.dataset.day === '2026-04-21').classList.contains('new'), true);
    assert.equal(all(template, x => x.dataset.action === 'pickerSwitch')[0].textContent, 'فروردین 1405');
    assert.equal(all(template, x => x.dataset.action === 'next')[0].title, 'ماه بعد');
});

test('month navigation clamps Persian end-of-month and preserves clock time', () => {
    const { calendar, createPicker } = fixture();
    const picker = createPicker('1405/6/31 13:45', 'L LT');
    assert.equal(picker.date().format('YYYY-MM-DD HH:mm'), '2026-09-22 13:45');
    picker.date(picker._add(picker.date(), 1, 'M'));
    assert.equal(picker.input.value, '1405/7/30 13:45');
    assert.equal(calendar.startOf(picker.date(), 'M').format('YYYY-MM-DD HH:mm'), '2026-09-23 00:00');
});

test('Persian min/max dates are enforced in the native month and day views', () => {
    const { createPicker } = fixture();
    const picker = createPicker('1405/1/5', 'L', { minDate: '1405/1/3', maxDate: '1405/1/10' });
    const grid = picker._dateTemplate();
    const days = all(grid, x => x.dataset.action === 'selectDay');
    assert.equal(days.find(x => x.dataset.day === '2026-03-22').classList.contains('disabled'), true);
    assert.equal(days.find(x => x.dataset.day === '2026-03-25').classList.contains('disabled'), false);
    assert.equal(days.find(x => x.dataset.day === '2026-03-31').classList.contains('disabled'), true);
    picker.date('1405/1/12');
    assert.equal(picker.input.value, '1405/1/5');
});

test('English picker retains Gregorian behavior', () => {
    const { createPicker } = fixture(false);
    const picker = createPicker('03/21/2026');
    assert.equal(picker.date().format('YYYY-MM-DD'), '2026-03-21');
    assert.equal(picker.input.value, '03/21/2026');
    assert.equal(all(picker._dateTemplate(), x => x.dataset.action === 'pickerSwitch')[0].textContent, 'March 2026');
});
