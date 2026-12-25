<script setup lang="ts">
import InfoPage from '@/components/InfoPage.vue'
</script>

<template>
  <InfoPage title="Regulamin serwisu naukalinux.pl">
    <h2>§1. Postanowienia ogólne</h2>
    <ol>
      <li>Serwis naukalinux.pl (dalej „Serwis”) prowadzą studenci Politechniki Białostockiej w ramach pracy inżynierskiej.</li>
      <li>Kontakt z prowadzącymi: <a href="mailto:naukalinux@int.pl">naukalinux@int.pl</a>.</li>
      <li>Regulamin określa zasady korzystania z Serwisu. Założenie konta oznacza akceptację Regulaminu.</li>
    </ol>

    <h2>§2. Konto użytkownika</h2>
    <ol>
      <li>Aby założyć konto, kliknij przycisk „Zarejestruj” lub „Dołącz za darmo” na stronie głównej i podaj wymagane dane.</li>
      <li>Użytkownik odpowiada za podanie prawdziwego adresu e-mail i za zachowanie hasła w tajemnicy.</li>
      <li>Aby usunąć konto, wejdź w „Mój profil”, następnie w „Ustawienia” i kliknij „Usuń konto”. Usunięcie konta usuwa też zapisane postępy w kursach.</li>
    </ol>

    <h2>§3. Korzystanie z maszyn wirtualnych</h2>
    <ol>
      <li>W ramach kursów Serwis udostępnia maszyny z systemem Linux uruchamiane w przeglądarce. Służą one wyłącznie do nauki.</li>
      <li>
        Zabronione jest w szczególności:
        <ul>
          <li>atakowanie innych systemów, sieci lub użytkowników,</li>
          <li>kopanie kryptowalut,</li>
          <li>obchodzenie limitów i zabezpieczeń Serwisu,</li>
          <li>przechowywanie lub rozpowszechnianie treści niezgodnych z prawem.</li>
        </ul>
      </li>
      <li>Sesja maszyny wygasa po określonym czasie. Dane zapisane na maszynie mogą wtedy zostać usunięte i nie ma możliwości ich odzyskania.</li>
      <li>Za naruszenie zasad z ust. 2 prowadzący mogą zablokować lub usunąć konto.</li>
    </ol>

    <h2>§4. Odpłatność i dostępność</h2>
    <ol>
      <li>Korzystanie z Serwisu jest bezpłatne.</li>
      <li>Serwis działa w obecnej postaci, bez gwarancji ciągłej dostępności. Prowadzący mogą wprowadzać przerwy techniczne i zmieniać zakres funkcji.</li>
      <li>Prowadzący nie odpowiadają za skutki przerw w działaniu ani za utratę danych z maszyn wirtualnych.</li>
    </ol>

    <h2>§5. Zgłaszanie problemów</h2>
    <ol>
      <li>Błędy, problemy i reklamacje można zgłaszać na adres <a href="mailto:naukalinux@int.pl">naukalinux@int.pl</a>.</li>
      <li>Zgłoszenie powinno zawierać adres e-mail konta i krótki opis problemu.</li>
    </ol>

    <h2>§6. Zmiany Regulaminu</h2>
    <ol>
      <li>Prowadzący mogą zmienić Regulamin.</li>
      <li>O zmianach informują użytkowników mailowo, na adres podany przy zakładaniu konta.</li>
      <li>Dalsze korzystanie z Serwisu po wejściu zmian w życie oznacza ich akceptację. Jeśli użytkownik się na nie nie zgadza, może usunąć konto.</li>
    </ol>

    <h2>§7. Postanowienia końcowe</h2>
    <ol>
      <li>Zasady przetwarzania danych osobowych opisuje <router-link to="/polityka-prywatnosci">Polityka prywatności</router-link>.</li>
      <li>Regulamin obowiązuje od 28.11.2026.</li>
    </ol>
  </InfoPage>
</template>
