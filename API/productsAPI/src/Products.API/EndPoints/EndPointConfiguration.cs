using Products.API.Auth;

public static class EndPointConfiguration{
    public static void ConfigureApi(this WebApplication app){
        app.MapGet("/GetAllProducts",ProductsAPI.GetAllProducts);
        app.MapPost("/AddProduct",ProductsAPI.AddProducts);
        app.MapPut("/UpdateProduct",ProductsAPI.UpdateProduct);
        app.MapDelete("/DeleteProduct",ProductsAPI.DeleteProduct);
        app.MapPost("/SaveBill",BillAPI.Billing);
        app.MapGet("/GetAllBills", BillAPI.GetAllBills);
        app.MapPut("/AddElectronicBill", BillAPI.AddElectronicBill).RequireAuthorization(Policies.BillsWrite);
        app.MapPost("/EmitElectronicBill", BillAPI.EmitElectronicBill);
        app.MapGet("/GetCommerceInformation", CommerceInformationAPI.getCommerceInformation).RequireAuthorization(Policies.CommerceRead);
        app.MapPost("/UpdateCommerceInformation", CommerceInformationAPI.updateCommerceInformation).RequireAuthorization(Policies.Administrator);
        app.MapPost("/SaveCertificateForCommerce", CommerceInformationAPI.SaveCertificateForCommerceAsync).RequireAuthorization(Policies.Administrator);
        app.MapGet("/GetCertificate", CommerceInformationAPI.GetCertificate).RequireAuthorization(Policies.CertificateRead);
        app.MapPost("/SaveLogo", CommerceInformationAPI.SaveLogo).RequireAuthorization(Policies.Administrator);
        app.MapGet("/GetLogo", CommerceInformationAPI.GetLogo);
        app.MapGet("/GetUsers", UserAPI.GetUsers).RequireAuthorization(Policies.Administrator);
        app.MapPost("/AddUser", UserAPI.SaveUser).RequireAuthorization(Policies.Administrator);
        app.MapDelete("/DeleteUser", UserAPI.DeleteUser).RequireAuthorization(Policies.Administrator);
        app.MapPost("/UpdateUser", UserAPI.UpdateUser).RequireAuthorization(Policies.Administrator);
        app.MapGet("/GetUserById", UserAPI.GetUserById).RequireAuthorization(Policies.Administrator);
        app.MapGet("/GetAllCombos", CombosAPI.GetCombos);
        app.MapGet("/GetComboById", CombosAPI.GetComboById);
        app.MapPost("/AddCombo", CombosAPI.SaveCombo);
        app.MapDelete("/DeleteCombo", CombosAPI.DeleteCombo);
        app.MapPost("/UpdateCombo", CombosAPI.UpdateCombo);
        app.MapGet("/GetClient", ClientAPI.GetClient);
        app.MapPost("/AddClient", ClientAPI.AddClient);
        app.MapGet("/GetReport", BillAPI.GetDailyReport);
    }
}