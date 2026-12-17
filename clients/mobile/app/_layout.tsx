import { PushNavigation } from "../src/push-navigation";
import { Stack } from "expo-router";
import { SafeAreaProvider } from "react-native-safe-area-context";
import { Provider } from "../src/ui";
export default function Layout() {
  return (
    <SafeAreaProvider>
      <Provider>
        <PushNavigation />
        <Stack screenOptions={{ headerShown: false, animation: "fade" }} />
      </Provider>
    </SafeAreaProvider>
  );
}
