const assert = require('node:assert/strict');
const { test } = require('node:test');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const root = path.join(__dirname, '../../TSLog.Yard.WebUI/wwwroot/js');
const source = ['Common.js', 'Api.js', 'OperationPage.js'].map(name => fs.readFileSync(path.join(root, name), 'utf8')).join('\n');
const mono = 'I_PALLET_MONO_MONO';

function setup() {
    const values = {
        'operation-types-select': mono, 'vehicle-kinds-select': '20_TONS',
        'partners-select': '0061', 'vehicle-brand-input': 'Volvo', 'vehicle-model-input': 'Volvo',
        'vehicle-number-input': 'TEST', 'driver-name-input': 'Test driver',
        'trailer-number-input': '', 'driver-phone-number-input': '',
        'partner-manager-name-input': '', 'partner-manager-phone-number-input': '', 'partner-manager-email-input': ''
    };
    const requests = [];
    const context = vm.createContext({
        URLSearchParams, location: { href: 'https://example.test/OperationPage', search: '' },
        document: { addEventListener() {}, getElementById: id => id === 'parkingCheck' ? null
            : id === 'note-textarea' ? { innerHTML: '' } : { value: values[id] ?? '' } },
        viewUtils: { showError: message => assert.fail(message) }, alert: message => assert.fail(message),
        fetch: async (url, options) => {
            requests.push({ url, options, body: options?.body ? JSON.parse(options.body) : null });
            return { status: 201, json: async () => ({ id: 12345, typeCode: mono }) };
        }
    });
    vm.runInContext(source + '\nglobalThis.page = operationPage; globalThis.client = api;', context);
    context.page.planWorkStartDate = new Date('2030-01-15T13:00:00');
    context.page.planWorkFinishDate = new Date('2030-01-15T14:00:00');
    context.page.selectedWarehouseActions = { TEST_INCOME: {} };
    context.page.kind = 'I';
    return { context, requests };
}

for (const [action, method, endpoint, partner] of [
    ['CREATE', 'createOperation', 'CreateOperation', false],
    ['COPY', 'createOperation', 'CreateOperation', false],
    ['CREATE_CONFIRM', 'createConfirmOperation', 'CreateConfirmOperation', false],
    ['COPY_CONFIRM', 'createConfirmOperation', 'CreateConfirmOperation', false],
    ['CREATE_BY_PARTNER', 'createOperationByPartner', 'CreateOperationByPartner', true],
    ['COPY_BY_PARTNER', 'createOperationByPartner', 'CreateOperationByPartner', true]
]) {
    test(`${action}: form and real API send MONO with an income and handle successful creation`, async () => {
        const { context, requests } = setup();
        context.page.action = action;
        await context.page[method]();
        assert.equal(requests.length, 1);
        const r = requests[0];
        assert.equal(r.url, './api/v1/yard/' + endpoint);
        assert.equal(r.options.method, 'PUT');
        assert.equal(r.body.operationTypeCode, mono);
        assert.equal(r.body.vehicleKindCode, '20_TONS');
        assert.equal(r.body.warehouseActions[0].kind, 'I');
        assert.equal(r.body.warehouseActions[0].id, 'TEST_INCOME');
        assert.ok(r.body.startDate.length > 0);
        assert.equal(context.location.href, `https://example.test/OperationPage?id=12345&action=${partner ? 'VIEW_BY_PARTNER' : 'VIEW'}`);
    });
}

test('copy buttons navigate to the matching copy modes', () => {
    const { context } = setup();
    context.page.id = 12345;
    for (const [method, mode] of [['copyOperation', 'COPY'], ['copyConfirmOperation', 'COPY_CONFIRM'], ['copyOperationByPartner', 'COPY_BY_PARTNER']]) {
        context.page[method]();
        assert.equal(context.location.href, `/OperationPage?id=12345&action=${mode}`);
    }
});

test('real API keeps MONO in duration, calendar, gate and filling-duration requests', async () => {
    const { context, requests } = setup();
    await context.client.getStandardPlanOperationDuration(mono, '20_TONS');
    await context.client.getAvailableIntervals('15.01.2030', mono, '20_TONS');
    await context.client.getAvailableGates('15.01.2030 13:00:00', '15.01.2030 14:00:00', mono, '20_TONS', -1);
    for (const r of requests) assert.equal(new URL(r.url, 'https://example.test').searchParams.get('operation_type'), mono);
    await context.client.getFillingPlanOperationDuration(mono, '20_TONS', [{ kind: 'I', id: 'TEST_INCOME' }]);
    assert.equal(requests[3].body.operationTypeCode, mono);
    assert.equal(requests[3].body.warehouseActions[0].kind, 'I');
});
