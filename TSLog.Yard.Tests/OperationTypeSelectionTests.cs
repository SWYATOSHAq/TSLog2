using TSLog.Yard.BO;
using TSLog.Yard.WebUI.Models;

namespace TSLog.Yard.Tests;

[TestClass]
public class OperationTypeSelectionTests
{
    private static OperationType Type(string code, string label = "Название из справочника") =>
        new(1, code.StartsWith("I_") ? OperationType.TypeDirection.In : OperationType.TypeDirection.Out,
            code.Contains("PALLET"), code, label, label, label, label, 3600);

    [TestMethod]
    public void MonoPalletReceiptIsSelectableByCodeRegardlessOfLabel()
    {
        foreach (var label in new[] { "Приемка МОНО пал.", "Приемка  МОНО пал.", "Приёмка\u00a0МОНО пал.", "Паллетная МОНО", "" })
            Assert.IsTrue(OperationTypesModel.IsSelectable(Type("I_PALLET_MONO_MONO", label)), label);
    }

    [TestMethod]
    public void CompactFiltersContainFiveAllowedTypesAndKeepSelectedMono()
    {
        var codes = new[] { "I_PALLET_MONO_MONO", "I_PALLET_MIX_MIX", "I_BOX_MIX", "O_PALLET", "O_BOX_MIX",
            "I_PALLET_MIX_MONO", "I_BOX_MONO", "O_BOX_MONO" };
        var model = new OperationTypesModel(codes.Select(c => Type(c)).ToArray(), "I_PALLET_MONO_MONO",
            true, true, "Все типы операций", "", "");

        CollectionAssert.AreEqual(codes.Take(5).ToArray(), model.OperationTypes.Select(t => t.Code).ToArray());
        Assert.AreEqual("I_PALLET_MONO_MONO", model.SelectedType);
    }

    [TestMethod]
    public void OtherPreviouslyRemovedTypesRemainUnavailableEvenWithMonoLabel()
    {
        foreach (var code in new[] { "I_PALLET_MIX_MONO", "I_BOX_MONO", "O_BOX_MONO", "UNKNOWN" })
            Assert.IsFalse(OperationTypesModel.IsSelectable(Type(code, "Приемка МОНО пал.")), code);
    }

    [TestMethod]
    public void FullCardAndPrintModelsKeepHistoricTypesForDisplay()
    {
        var historical = Type("I_BOX_MONO");
        var mono = Type("I_PALLET_MONO_MONO", "Приемка МОНО пал.");
        var model = new OperationTypesModel([historical, mono], historical.Code, true, false, "", "", "");

        Assert.AreEqual(2, model.OperationTypes.Length);
        Assert.AreEqual(historical.Code, model.SelectedType);
        Assert.AreEqual("Приемка МОНО пал.", model.OperationTypes[1].ToString());
    }
}
