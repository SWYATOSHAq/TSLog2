using System.Reflection;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using TSLog.Authorization;
using TSLog.Common.BO;
using TSLog.Partners.BO;
using TSLog.Products.BO;
using TSLog.Staff.BO;
using TSLog.WarehouseActions.BO;
using TSLog.Yard.BO;
using TSLog.Yard.WebUI.Pages.api.v1;
using OperationType = TSLog.Yard.BO.OperationType;

namespace TSLog.Yard.Tests;

// Реальные контроллер и Processor, хранилище в памяти: тесты не обращаются к рабочим БД.
[TestClass]
public class MonoOperationWorkflowTests
{
    [TestMethod]
    public async Task CreateMonoCardSavesTypeAndIncomeAndCanBeReadBack()
    {
        var s = new Scenario();
        var result = await s.Create("CREATE");
        s.AssertSaved(result);
        Assert.IsFalse(s.Saved!.Parking);
        Assert.AreEqual("CREATED", s.Saved.State.Code);
        Assert.AreEqual(1800d, (double)result["planDuration"]!);
    }

    [TestMethod]
    public async Task CreateMonoWithConfirmationAndPartnerCreationPreserveType()
    {
        foreach (var mode in new[] { "CREATE_CONFIRM", "CREATE_BY_PARTNER" })
        {
            var s = new Scenario();
            var result = await s.Create(mode);
            s.AssertSaved(result);
            Assert.AreEqual(mode == "CREATE_CONFIRM", s.Saved!.Parking);
        }
    }

    [TestMethod]
    public async Task SaveExistingMonoCardRetainsItsTypeIncomeAndCreatedState()
    {
        var s = new Scenario();
        await s.Create("CREATE");
        s.Data["id"] = s.Saved!.Id.ToString();
        s.Data["vehicleBrand"] = "Updated brand";
        s.BindBody();
        var text = await s.Controller.EditOperation();
        Assert.AreEqual(200, s.Controller.Response.StatusCode, text);
        s.AssertSaved(JObject.Parse(text));
        Assert.AreEqual("Updated brand", s.Saved.VehicleBrand);
        Assert.AreEqual("CREATED", s.Saved.State.Code);
    }

    [TestMethod]
    public void MonoDurationCalendarAndGateEndpointsReceiveTheSameTypeCode()
    {
        var s = new Scenario();
        s.Query($"?operation_type={Scenario.Mono}&vehicle_kind=20_TONS");
        Assert.AreEqual(3600, int.Parse(s.Controller.GetStandardPlanOperationDuration()));
        Assert.AreEqual(200, s.Controller.Response.StatusCode);

        s.Query($"?operation_type={Scenario.Mono}&vehicle_kind=20_TONS&date=2030-01-15");
        Assert.IsTrue(JArray.Parse(s.Controller.GetAvailableIntervals()).Count > 0);
        Assert.AreEqual(200, s.Controller.Response.StatusCode);

        s.Query($"?operation_type={Scenario.Mono}&vehicle_kind=20_TONS&start_date=2030-01-15T13:00:00&finish_date=2030-01-15T14:00:00&operation_id=-1");
        Assert.IsTrue(JArray.Parse(s.Controller.GetAvailableGates()).Count > 0);
        Assert.AreEqual(200, s.Controller.Response.StatusCode);
        CollectionAssert.AreEquivalent(new[] { "duration", "intervals", "gates" }, s.PlanningCalls.ToArray());
    }

    private sealed class Scenario
    {
        public const string Mono = "I_PALLET_MONO_MONO";
        public Operation? Saved;
        public readonly List<string> PlanningCalls = [];
        public readonly JObject Data;
        public readonly YardController Controller;
        private readonly OperationType _type = new(1, OperationType.TypeDirection.In, true, Mono,
            "Приемка МОНО пал.", "Приемка МОНО пал.", "", "Приемка МОНО пал.", 3600);
        private readonly VehicleKind _vehicle = new(1, "20_TONS", "20t", "20t", "", "20t", 20000, 33, 13, 2);
        private readonly WarehouseAction _income;

        public Scenario()
        {
            var partner = new Partner("0061", "Test partner");
            var date = DateTime.Today.AddDays(3).AddHours(13);
            _income = new WarehouseAction(ActionKind.Income, "TEST_INCOME", "77", partner, "77", date, date, true, "");
            var storage = DispatchProxy.Create<IYardStorage, OperationEditGateTests.StubProxy>();
            ((OperationEditGateTests.StubProxy)(object)storage).Handler = (method, args) =>
            {
                switch (method.Name)
                {
                    case "GetOperationType": Assert.AreEqual(Mono, args![0]); return _type;
                    case "GetVehicleKind": Assert.AreEqual("20_TONS", args![0]); return _vehicle;
                    case "GetOperationState": return new Entity(1, (string)args![0]!, "Created");
                    case "GetPartner": Assert.AreEqual("0061", args![0]); return partner;
                    case "GetPartnerManagers": return new[] { Employee.Null };
                    case "GetEmployeeByAdLogin": return Employee.Null;
                    case "GetWarehouseAction":
                        Assert.AreEqual(ActionKind.Income, args![0]); Assert.AreEqual(_income.Id, args[1]); return _income;
                    case "GetWarehouseActionLines":
                        Assert.AreEqual(ActionKind.Income, args![0]);
                        return new[] { new LineBase(1, Product.Null, 10, 0, MeasureUnit.Null) { PlanPalletsCount = 10 } };
                    case "GetDuration":
                        Assert.AreEqual(Mono, ((OperationType)args![0]!).Code);
                        PlanningCalls.Add("duration"); args[2] = 870; args[3] = 2730; return (short)3600;
                    case "GetAvalibleIntervals":
                        Assert.AreEqual(Mono, ((OperationType)args![2]!).Code); PlanningCalls.Add("intervals");
                        return new[] { new Interval((DateTime)args[0]!, ((DateTime)args[0]!).AddHours(12)) };
                    case "GetAvalibleGates":
                        Assert.AreEqual(Mono, ((OperationType)args![0]!).Code); PlanningCalls.Add("gates");
                        return new[] { new Gate(1, "GATE_1", "Gate 1") };
                    case "AddOperation":
                        Saved = (Operation)args![0]!; Assert.AreEqual(Mono, Saved.Type.Code); Saved.Id = 12345; return Saved;
                    case "GetOperation": Assert.AreEqual(Saved!.Id, args![0]); return Saved;
                    case "AddAction": ((Operation)args![0]!).AddAction((WarehouseAction)args[1]!); return null;
                    case "EditOperation":
                    case "SetResponsibleOfficer":
                    case "AddOperationLog": return null;
                    default: throw new InvalidOperationException("Unexpected storage call: " + method.Name);
                }
            };
            var rights = DispatchProxy.Create<IRightsChecker, OperationEditGateTests.StubProxy>();
            ((OperationEditGateTests.StubProxy)(object)rights).Handler = (method, _) =>
                method.Name == "GetPartnerIdByUser" ? "0061" : true;
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["UseAuthentication"] = "true" }).Build();
            Controller = new YardController(configuration, storage, rights, NullLogger<YardController>.Instance, NullLoggerFactory.Instance);
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "test")], "test")) };
            Controller.ControllerContext = new ControllerContext { HttpContext = http };
            Data = new JObject {
                ["operationTypeCode"] = Mono, ["vehicleKindCode"] = "20_TONS", ["startDate"] = date.ToString("dd.MM.yyyy HH:mm:ss"),
                ["vehicleBrand"] = "Volvo", ["vehicleModel"] = "Volvo", ["vehicleNumber"] = "TEST", ["trailerNumber"] = "",
                ["driverName"] = "Test driver", ["driverPhoneNumber"] = "", ["partnerId"] = "0061", ["onParking"] = false,
                ["partnerManagerName"] = "", ["partnerManagerPhoneNumber"] = "", ["partnerManagerEmail"] = "", ["note"] = "",
                ["warehouseActions"] = new JArray(new JObject { ["kind"] = "I", ["id"] = _income.Id })
            };
        }

        public void BindBody() => Controller.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(Data.ToString()));
        public void Query(string query) => Controller.Request.QueryString = new QueryString(query);
        public async Task<JObject> Create(string mode)
        {
            BindBody();
            var text = mode switch {
                "CREATE_CONFIRM" => await Controller.CreateConfirmOperation(),
                "CREATE_BY_PARTNER" => await Controller.CreateOperationByPartner(),
                _ => await Controller.CreateOperation()
            };
            Assert.AreEqual(201, Controller.Response.StatusCode, text);
            return JObject.Parse(text);
        }
        public void AssertSaved(JObject result)
        {
            Assert.AreEqual(Mono, (string?)result["typeCode"]);
            Assert.IsTrue((double)result["planDuration"]! > 0);
            Assert.AreEqual(1, Saved!.GetActions().Length);
            Assert.AreEqual(ActionKind.Income, Saved.GetActions()[0].Kind);
            Assert.AreEqual("0061", (string?)result["partnerId"]);
        }
    }
}
