const assert = require('node:assert/strict');
const { test } = require('node:test');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const source = fs.readFileSync(path.join(__dirname, '../../TSLog.Yard.WebUI/wwwroot/js/OperationPage.js'), 'utf8');

function setup({ disabled = false, parking = true, controls = true } = {}) {
    const options = [
        { value: '', id: '', hidden: false },
        { value: '1', id: 'gate-1', hidden: false },
        { value: '7', id: 'gate-7', hidden: false }
    ];
    const select = { value: '', disabled, children: options };
    const checkbox = { checked: parking, disabled: false };
    const elements = {
        'gates-select': controls ? select : null,
        parkingCheck: controls ? checkbox : null,
        'operation-types-select': { value: 'I_PALLET_MIX_MIX' },
        'vehicle-kinds-select': { value: 'TRUCK' }
    };
    let requests = 0;
    let availableGates = [{ id: 1 }, { id: 7 }];
    const alerts = [];
    const context = vm.createContext({
        location: { href: 'https://example.test/OperationPage' },
        utils: { nullDate: new Date(0), dateTimeToString: String },
        document: { getElementById: id => elements[id] ?? null, addEventListener() {} },
        api: { getAvailableGates: async () => { requests++; return { code: 0, availableGates }; } },
        alert: message => alerts.push(message),
        viewUtils: { showError: message => assert.fail(message) }
    });
    vm.runInContext(source + '\nglobalThis.page = operationPage;', context);
    context.page.action = 'VIEW';
    return { page: context.page, select, checkbox, options, alerts,
        requests: () => requests, available: gates => { availableGates = gates; } };
}

test('parking is loaded from API and no gate is selected or requested', async () => {
    const s = setup({ parking: false });
    await s.page.initializeGates({ onParking: true, gateCode: '' }, false, false, true, false);
    assert.equal(s.checkbox.checked, true);
    assert.equal(s.select.value, '');
    assert.equal(s.select.disabled, true);
    assert.equal(s.requests(), 0);
});

test('completed parking card cannot enable gates by toggling parking', async () => {
    const s = setup({ parking: false });
    await s.page.initializeGates({ onParking: true }, false, false, false, false);
    assert.equal(s.checkbox.disabled, true);
    s.checkbox.checked = false;
    await s.page.onChangeParking();
    assert.equal(s.select.disabled, true);
    assert.equal(s.requests(), 0);
});

test('stored gate is preserved for completed work and parking is reset from API', async () => {
    const s = setup();
    await s.page.initializeGates({ onParking: false, gateCode: '7' }, false, false, false, false);
    assert.equal(s.checkbox.checked, false);
    assert.equal(s.checkbox.disabled, true);
    assert.equal(s.select.value, '7');
    assert.equal(s.select.disabled, true);
});

test('server rights and partner lock keep both controls disabled', async () => {
    for (const serverDisabled of [false, true]) {
        const s = setup({ disabled: serverDisabled });
        await s.page.initializeGates({ onParking: false, gateCode: '7' }, false, false, true, !serverDisabled);
        assert.equal(s.checkbox.disabled, true);
        assert.equal(s.select.disabled, true);
        assert.equal(s.select.value, '7');
        assert.equal(s.requests(), 0);
    }
});

test('new card with null operation and cards without controls initialize safely', async () => {
    const s = setup();
    s.page.action = 'CREATE';
    await s.page.initializeGates(null, false, false, true, false);
    assert.equal(s.checkbox.checked, false);
    assert.equal(s.select.value, '');
    const hidden = setup({ controls: false });
    await hidden.page.initializeGates(null, false, false, true, false);
    await hidden.page.onChangeParking();
    await hidden.page.changeGates();
    assert.equal(hidden.requests(), 0);
});

test('copy does not inherit parking or a gate from the original', async () => {
    const s = setup();
    s.page.action = 'COPY';
    await s.page.initializeGates({ onParking: true, gateCode: '7' }, true, false, true, false);
    assert.equal(s.checkbox.checked, false);
    assert.equal(s.select.value, '');
    assert.equal(s.select.disabled, false);
    assert.equal(s.requests(), 0);
});

test('changing parking clears a gate and refreshes availability when leaving parking', async () => {
    const s = setup();
    await s.page.initializeGates({ onParking: false, gateCode: '7' }, false, false, true, false);
    s.checkbox.checked = true;
    await s.page.onChangeParking();
    assert.equal(s.select.value, '');
    assert.equal(s.select.disabled, true);
    s.checkbox.checked = false;
    await s.page.onChangeParking();
    assert.equal(s.select.disabled, false);
    assert.equal(s.select.value, '');
    assert.equal(s.requests(), 2);
});

test('availability refresh restores gates that become free and clears an unavailable selection', async () => {
    const s = setup({ parking: false });
    s.select.value = '7';
    s.available([{ id: 1 }]);
    await s.page.changeGates();
    assert.equal(s.select.value, '');
    assert.equal(s.options[2].hidden, true);
    assert.equal(s.alerts.length, 1);
    s.available([{ id: 7 }]);
    await s.page.changeGates();
    assert.equal(s.options[2].hidden, false);
    assert.equal(s.options[1].hidden, true);
    assert.equal(s.select.value, '');
});

test('editing omits inaccessible parking and sends an explicit false when unchecked', async () => {
    for (const controls of [false, true]) {
        const s = setup({ controls, parking: false });
        let payload;
        // Use the page's own realm to exercise the actual request serialization.
        const input = { value: 'filled', innerHTML: '' };
        const context = vm.createContext({
            location: { href: 'https://example.test/OperationPage', reload() {} },
            utils: { nullDate: new Date(0), dateTimeToString: String },
            document: {
                addEventListener() {},
                getElementById: id => id === 'parkingCheck' ? (controls ? s.checkbox : null) : input
            },
            api: { editOperation: async data => { payload = JSON.parse(JSON.stringify(data)); return { code: 0 }; } },
            viewUtils: { showError: message => assert.fail(message) },
            alert: message => assert.fail(message)
        });
        vm.runInContext(source + '\nglobalThis.page = operationPage;', context);
        context.page.planWorkStartDate = new Date(1000);
        context.page.planWorkFinishDate = new Date(2000);
        context.page.selectedWarehouseActions = { '77': {} };
        await context.page.editOperation();
        assert.equal(Object.hasOwn(payload, 'onParking'), controls);
        if (controls) assert.equal(payload.onParking, false);
    }
});

test('new and copied cards retain selectable MONO while excluding the other removed types', () => {
    const s = setup();
    for (const preserve of [false, true]) {
        const codes = ['', 'I_PALLET_MONO_MONO', 'I_PALLET_MIX_MIX', 'I_BOX_MIX', 'O_PALLET', 'O_BOX_MIX',
            'I_PALLET_MIX_MONO', 'I_BOX_MONO', 'O_BOX_MONO'];
        const select = { options: [], value: '' };
        select.options = codes.map((value, index) => ({ value, disabled: false,
            dataset: { selectable: index >= 1 && index <= 5 ? 'true' : 'false' },
            remove() { select.options = select.options.filter(option => option !== this); }
        }));
        s.page.restrictOperationTypes(select, 'I_PALLET_MONO_MONO', preserve);
        assert.deepEqual(select.options.map(option => option.value), codes.slice(0, 6));
        assert.equal(select.value, 'I_PALLET_MONO_MONO');
        assert.equal(select.options[1].disabled, false);
    }
});

test('existing card keeps an excluded historical type visible but disabled', () => {
    const s = setup();
    const historical = { value: 'I_BOX_MONO', dataset: { selectable: 'false' }, disabled: false };
    const select = { options: [{ value: '', dataset: {} }, historical], value: '' };
    s.page.restrictOperationTypes(select, 'I_BOX_MONO', true);
    assert.equal(select.value, 'I_BOX_MONO');
    assert.equal(historical.disabled, true);
});
