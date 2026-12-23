namespace VanillaQoL
{
    internal static class PartyMenu
    {
        internal static bool Open=>BuildingOrders.demolition?.IsMenuOpen==true;
        internal static bool Blocks=>Open || BuildingOrders.demolition?.IsInputShieldActive==true;
        internal static string T(string de,string en)=>FatControler.locale=="dede"?de:en;
        internal static void Close()=>BuildingOrders.demolition?.CloseMenu();
    }
}
