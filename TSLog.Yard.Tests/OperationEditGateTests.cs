using System.Reflection;
using System.Security.Claims;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using TSLog.Authorization;
using TSLog.Common.BO;
using TSLog.Partners.BO;
using TSLog.Staff.BO;
using TSLog.Yard.BO;
using TSLog.Yard.Logic;
using OperationType = TSLog.Yard.BO.OperationType;

namespace TSLog.Yard.Tests;

// Только память: соединения с БД и общие DB-fixtures не используются.
[TestClass]
public class OperationEditGateTests
{
    [TestMethod]
    public void ChangingVehicleOnCreatedOperationDoesNotConfirmOrAssignGate()
    {
        var scenario = new EditScenario("CREATED");
        scenario.Data["vehicleKindCode"] = "20_TONS";
        scenario.Data["finishDate"] = "2026-11-25T16:15:48";

        var result = scenario.Save();

        Assert.AreEqual("CREATED", (string?)result["stateCode"]);
        Assert.AreEqual("", (string?)result["gateCode"]);
        Assert.AreEqual(0, scenario.GateCalls.Count);
        Assert.AreEqual("20_TONS", scenario.Operation.VehicleKind.Code);
        Assert.AreEqual(new DateTime(2026, 11, 25, 16, 15, 48), scenario.Operation.PlanWorkFinishDate);
    }

    [TestMethod]
    public void ExplicitGateStillConfirmsCreatedOperation()
    {
        var scenario = new EditScenario("CREATED");
        scenario.Data["gateCode"] = "GATE_7";

        var result = scenario.Save();

        Assert.AreEqual("CONFIRMED", (string?)result["stateCode"]);
        Assert.AreEqual("GATE_7", (string?)result["gateCode"]);
        Assert.AreEqual("GATE_7", scenario.GateCalls.Single()?.Code);
    }

    [TestMethod]
    public void ConfirmedAndArrivedOperationsStillReassignGatesWhenVehicleChanges()
    {
        foreach (var state in new[] { "CONFIRMED", "STARTED" })
        {
            var scenario = new EditScenario(state);
            scenario.Data["vehicleKindCode"] = "20_TONS";

            scenario.Save();

            Assert.AreEqual(1, scenario.GateCalls.Count);
            Assert.IsNull(scenario.GateCalls[0]); // Автоподбор остаётся для подтверждённой заявки.
            Assert.AreEqual(state, scenario.Operation.State.Code);
        }
    }

    [TestMethod]
    public void ChangingOnlyTypeReassignsGateAndUsesNewTypeForDuration()
    {
        var scenario = new EditScenario("CONFIRMED");
        scenario.Data["operationTypeCode"] = "O_PALLET";
        scenario.Data["startDate"] = "25.11.2026 13:30:00";

        scenario.Save();

        Assert.AreEqual("O_PALLET", scenario.DurationType?.Code);
        Assert.AreEqual(1, scenario.GateCalls.Count);
    }

    [TestMethod]
    public void ParkingConfirmationDoesNotAssignGate()
    {
        var scenario = new EditScenario("CREATED");
        scenario.Data["onParking"] = true;
        scenario.Data["vehicleKindCode"] = "20_TONS";

        var result = scenario.Save();

        Assert.AreEqual("CONFIRMED", (string?)result["stateCode"]);
        Assert.AreEqual(true, (bool?)result["onParking"]);
        Assert.AreEqual(0, scenario.GateCalls.Count);
    }

    [TestMethod]
    public void MissingParkingFieldPreservesStoredValueAndExplicitFalseClearsIt()
    {
        var scenario = new EditScenario("CONFIRMED");
        scenario.Operation.Parking = true;
        scenario.Data.Remove("onParking");
        scenario.Save();
        Assert.IsTrue(scenario.Operation.Parking);

        scenario.Data["onParking"] = false;
        scenario.Save();
        Assert.IsFalse(scenario.Operation.Parking);
    }

    [TestMethod]
    public void EditingAttributesWithoutChangingPlanningDoesNotAssignGate()
    {
        var scenario = new EditScenario("CONFIRMED");
        scenario.Data["vehicleBrand"] = "Updated brand";

        scenario.Save();

        Assert.AreEqual(0, scenario.GateCalls.Count);
        Assert.AreEqual("Updated brand", scenario.Operation.VehicleBrand);
    }

    private sealed class EditScenario
    {
        public Operation Operation { get; }
        public JObject Data { get; }
        public List<Gate?> GateCalls { get; } = [];
        public OperationType? DurationType { get; private set; }
        private readonly Processor _processor;

        public EditScenario(string state)
        {
            var type = new OperationType(1, OperationType.TypeDirection.In, true,
                "I_PALLET_MIX_MIX", "In", "In", "In", "In", 3600);
            var vehicle = new VehicleKind(1, "1.5_TONS", "Small", "Small", "Small", "Small", 1500, 4, 3, 2);
            Operation = new Operation(10099640, "10099640", type,
                new DateTime(2026, 11, 25, 13, 30, 0), new DateTime(2026, 11, 25, 14, 9, 24),
                vehicle, "Volvo", "Volvo", "TEST", "", "Test driver", "",
                new Entity(1, state, state, displayName: state), 1, "", "", "", Employee.Null);
            Data = new JObject
            {
                ["id"] = "10099640", ["operationTypeCode"] = type.Code,
                ["vehicleKindCode"] = vehicle.Code, ["startDate"] = "", ["finishDate"] = "",
                ["vehicleBrand"] = "Volvo", ["vehicleModel"] = "Volvo", ["vehicleNumber"] = "TEST",
                ["trailerNumber"] = "", ["driverName"] = "Test driver", ["driverPhoneNumber"] = "",
                ["onParking"] = false, ["gateCode"] = "", ["partnerId"] = "0061",
                ["partnerManagerName"] = "", ["partnerManagerPhoneNumber"] = "",
                ["partnerManagerEmail"] = "", ["note"] = "", ["warehouseActions"] = new JArray()
            };
            var storage = DispatchProxy.Create<IYardStorage, StubProxy>();
            ((StubProxy)(object)storage).Handler = (method, args) =>
            {
                switch (method.Name)
                {
                    case "GetOperation": return Operation;
                    case "GetOperationType":
                        return new OperationType(2, OperationType.TypeDirection.Out, true,
                            (string)args![0]!, "Out", "Out", "Out", "Out", 3600);
                    case "GetVehicleKind":
                        return new VehicleKind(2, (string)args![0]!, "Truck", "Truck", "Truck", "Truck", 20000, 33, 13, 2);
                    case "GetPartner": return Partner.Null;
                    case "GetPartnerManagers": return new[] { Employee.Null };
                    case "GetEmployeeByAdLogin": return Employee.Null;
                    case "GetGate": return new Gate(7, (string)args![0]!, "Gate 7");
                    case "GetDuration":
                        DurationType = (OperationType)args![0]!;
                        args[2] = 3600;
                        args[3] = 0;
                        return (short)3600;
                    case "EditOperation":
                        // Поведение переданной функции БД: паркинг подтверждает CREATED.
                        if (Operation.Parking && Operation.State.Code == "CREATED")
                            Operation.State = new Entity(2, "CONFIRMED", "Confirmed");
                        return null;
                    case "SetOperationGate":
                        var requestedGate = (Gate?)args![1];
                        GateCalls.Add(requestedGate);
                        Operation.Gate = requestedGate ?? new Gate(1, "GATE_1", "Gate 1");
                        if (Operation.State.Code == "CREATED")
                            Operation.State = new Entity(2, "CONFIRMED", "Confirmed");
                        return Operation.Gate;
                    case "SetResponsibleOfficer":
                    case "AddOperationLog": return null;
                    default: throw new InvalidOperationException($"Unexpected storage call: {method.Name}");
                }
            };
            var rights = DispatchProxy.Create<IRightsChecker, StubProxy>();
            ((StubProxy)(object)rights).Handler = (_, _) => true;
            _processor = new Processor(new ConfigurationBuilder().Build(), storage, rights, NullLogger<Processor>.Instance);
        }

        public JObject Save()
        {
            var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "test")], "test"));
            var response = _processor.EditOperation(Data, user, out var status, out var message);
            Assert.AreEqual(200, status, message);
            return JObject.Parse(response);
        }
    }

    public class StubProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = null!;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args);
    }
}
