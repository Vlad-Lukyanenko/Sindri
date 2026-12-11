import { Header } from "./components/Header";
import { Hero } from "./components/Hero";
import { Capabilities } from "./components/Capabilities";
import { HowItWorks } from "./components/HowItWorks";
import { Architecture } from "./components/Architecture";
import { FinalCta } from "./components/FinalCta";
import { Footer } from "./components/Footer";

export default function App() {
  return (
    <div id="top" className="min-h-[100dvh] bg-app text-primary">
      <Header />
      <main>
        <Hero />
        <Capabilities />
        <HowItWorks />
        <Architecture />
        <FinalCta />
      </main>
      <Footer />
    </div>
  );
}