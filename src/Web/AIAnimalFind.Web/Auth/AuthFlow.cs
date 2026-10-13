namespace AIAnimalFind.Web.Auth;

/// <summary>The sign-in flow an Auth answer belongs to; it decides which message a status maps to (design section 3.4).</summary>
internal enum AuthFlow
{
    Register,
    Login,
    Google,
}
