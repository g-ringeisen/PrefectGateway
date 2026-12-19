namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>
/// Messages d'erreur affichés (charte : ce qui s'est passé, puis quoi faire ; jamais de message technique brut).
/// </summary>
public static class ErrorMessages
{
    public static string Describe(Exception error) => error switch
    {
        PrefectApiException { StatusCode: 401 } => "Votre session a expiré. Reconnectez-vous.",
        PrefectApiException { StatusCode: 403 } => "Vous n'avez pas les droits nécessaires pour cette action.",
        PrefectApiException { StatusCode: 404 } => "Cet élément n'existe pas ou ne vous est pas accessible.",
        PrefectApiException { StatusCode: 502 or 503 or 504 } => "Le serveur Prefect ne répond pas. Réessayez dans quelques instants.",
        _ => "Une erreur inattendue s'est produite. Réessayez.",
    };

    /// <summary>
    /// Erreur d'un lancement : les refus de Prefect (paramètres invalides, 400/409/422) sont expliqués avec
    /// son message, utile pour corriger la saisie ; le reste suit <see cref="Describe"/>.
    /// </summary>
    public static string DescribeLaunch(Exception error) => error switch
    {
        PrefectApiException { StatusCode: 403 } => "Vous n'avez pas le droit de lancer ce déploiement.",
        PrefectApiException { StatusCode: 400 or 409 or 422 } e => $"Prefect a refusé le lancement : {e.Message}",
        _ => Describe(error),
    };

    /// <summary>Erreur d'une action sur un run (annuler, réessayer, changer l'état).</summary>
    public static string DescribeRunAction(Exception error) => error switch
    {
        PrefectApiException { StatusCode: 409 } => "L'exécution doit être terminée pour cette action. Actualisez la page.",
        PrefectApiException { StatusCode: 400 or 422 } e => $"Prefect a refusé l'action : {e.Message}",
        _ => Describe(error),
    };
}
