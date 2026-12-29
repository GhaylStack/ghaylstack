import { Stack } from "expo-router";
import { StatusBar } from "expo-status-bar";
import { SafeAreaProvider } from "react-native-safe-area-context";
import { PushNavigation } from "../src/push-navigation";
import { Provider, useUI } from "../src/ui";

function Navigation() {
  const { dark, bg, ready, active } = useUI();
  return (
    <>
      <StatusBar style={dark ? "light" : "dark"} />
      <Stack
        screenOptions={{
          headerShown: false,
          animation: "fade",
          contentStyle: { backgroundColor: bg },
        }}
      >
        <Stack.Screen name="index" />
        <Stack.Protected guard={ready && active}>
          <Stack.Screen name="section/[name]" />
        </Stack.Protected>
      </Stack>
      <PushNavigation />
    </>
  );
}

export default function Layout() {
  return (
    <SafeAreaProvider>
      <Provider>
        <Navigation />
      </Provider>
    </SafeAreaProvider>
  );
}
