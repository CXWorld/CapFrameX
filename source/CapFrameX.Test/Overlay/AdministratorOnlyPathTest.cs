using System;
using System.IO;
using System.Security.AccessControl;
using CapFrameX.Overlay;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Overlay
{
    /// <summary>
    /// The portable version registered its Vulkan layer machine-wide from wherever it was extracted,
    /// usually a folder of the user, so any program of the user could replace the layer every Vulkan game
    /// loads. It is offered only for a folder that only administrators can change.
    /// </summary>
    [TestClass]
    public class AdministratorOnlyPathTest
    {
        [TestMethod]
        public void TheAclOfProgramFilesIsAdministratorOnly()
        {
            Assert.IsTrue(Evaluate("O:BAG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)(A;OICI;0x1200a9;;;AC)(A;OICIIO;GA;;;CO)"));
            Assert.IsTrue(AdministratorOnlyPath.IsAdministratorOnly(Environment.SystemDirectory));
        }

        [TestMethod]
        public void UsersWhoMayWriteOrOwnTheFolderAreNot()
        {
            Assert.IsFalse(Evaluate("O:BAG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1301bf;;;AU)"), "Authenticated Users: Modify");
            Assert.IsFalse(Evaluate("O:BAG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;0x100004;;;BU)"), "Users: append data");
            Assert.IsFalse(Evaluate("O:BUG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)"), "an owner may change the ACL");
            Assert.IsFalse(Evaluate("O:BAG:SYD:PAI(A;OICI;GW;;;WD)"), "Everyone: generic write");
        }

        [TestMethod]
        public void TheUsersTempFolderIsNot()
        {
            Assert.IsFalse(AdministratorOnlyPath.IsAdministratorOnly(Path.GetTempPath()));
        }

        private static bool Evaluate(string sddl)
        {
            var security = new DirectorySecurity();
            security.SetSecurityDescriptorSddlForm(sddl);
            return AdministratorOnlyPath.IsAdministratorOnly(security);
        }
    }
}
