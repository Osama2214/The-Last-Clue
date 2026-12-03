import type { ReactNode } from "react";
import { t } from "../../i18n";
import {
  ArrowUpRight, Chat, Clock, Eye, Fingerprint, Lock, Magnifier, People, Sparkle, Target,
} from "../../components/icons";
import "./landing.css";

const registerUrl = "/Account/Register";
const loginUrl = "/Account/Login";

function Eyebrow({ children, centered }: { children: ReactNode; centered?: boolean }) {
  return (
    <p className={centered ? "landing-eyebrow landing-eyebrow--center" : "landing-eyebrow"}>
      <span />
      {children}
      {centered && <span />}
    </p>
  );
}

function Hero() {
  return (
    <section className="landing-hero">
      <div className="landing-hero__art" aria-hidden="true">
        <Fingerprint className="landing-hero__print" />
      </div>
      <div className="landing-hero__frame" aria-hidden="true" />
      <div className="landing-hero__content">
        <Eyebrow centered>{t("A social deduction experience")}</Eyebrow>
        <h1 className="landing-hero__title">
          {t("Trust no one.")}
          <br />
          <em>{t("Find the truth.")}</em>
        </h1>
        <p className="landing-hero__intro">
          {t("A crime has been committed. The truth is buried in secrets, stories and evidence. Can your team uncover the criminal before the final clue?")}
        </p>
        <div className="landing-hero__actions">
          <a className="landing-btn landing-btn--gold" href={registerUrl}>
            {t("Enter the investigation")}
            <ArrowUpRight />
          </a>
          <a className="landing-btn landing-btn--ghost" href={loginUrl}>
            {t("Sign in")}
          </a>
        </div>
      </div>
      <div className="landing-stamp" aria-hidden="true">
        <span>{t("Classified")}</span>
        <small>THE LAST CLUE</small>
      </div>
      <div className="landing-hero__note" aria-hidden="true" dir="ltr">
        <span>EST. 2026</span>
        <i />
        <span>CASE FILES / 001</span>
      </div>
    </section>
  );
}

function CaseStrip() {
  const items: Array<[string, ReactNode, ReactNode]> = [
    [t("Case file No. 001"), <Lock />, t("Unsolved")],
    [t("Players"), <People />, <bdi dir="ltr">4 – 8</bdi>],
    [t("Rounds"), <Clock />, <bdi dir="ltr">3</bdi>],
    [t("Format"), <Eye />, t("Live online")],
  ];
  return (
    <section className="landing-strip" aria-label={t("Case details")}>
      <dl className="landing-strip__inner">
        {items.map(([term, icon, value]) => (
          <div key={term}>
            <dt>{term}</dt>
            <dd>{icon}{value}</dd>
          </div>
        ))}
      </dl>
    </section>
  );
}

function Steps() {
  const steps = [
    { icon: <Fingerprint />, title: t("Get your role"), text: t("Join a room with 4 to 8 players. You might be a detective, an innocent or the criminal. Your role is yours alone.") },
    { icon: <Chat />, title: t("Question everything"), text: t("Share your statement, question suspects and study the clues as the case unfolds across three rounds.") },
    { icon: <Target />, title: t("Make the call"), text: t("When the evidence is on the table, the detectives vote. Catch the criminal, or let them walk free.") },
  ];
  return (
    <section className="landing-section" aria-labelledby="landing-how">
      <div className="landing-heading">
        <Eyebrow centered>{t("The rules of the case")}</Eyebrow>
        <h2 id="landing-how">{t("Every detail matters.")}</h2>
        <p>{t("Read between the lines. Listen closely. And remember: the person telling the truth may be the one in the most danger.")}</p>
      </div>
      <ol className="landing-steps">
        {steps.map((step, index) => (
          <li className="landing-step" key={step.title}>
            <div className="landing-step__top">
              <span>{String(index + 1).padStart(2, "0")}</span>
              <span className="landing-icon">{step.icon}</span>
            </div>
            <h3>{step.title}</h3>
            <p>{step.text}</p>
          </li>
        ))}
      </ol>
    </section>
  );
}

function Features() {
  const features = [
    { icon: <Sparkle />, title: t("AI-crafted mysteries"), text: t("Fresh cases, suspects, motives and evidence make every investigation unpredictable.") },
    { icon: <Eye />, title: t("Secret roles"), text: t("Private information gives every player a reason to question what they hear.") },
    { icon: <People />, title: t("Live multiplayer"), text: t("Play together in real time, from 4 to 8 players, wherever you are.") },
    { icon: <Clock />, title: t("Three tense rounds"), text: t("A ticking clock keeps the pressure high from the first statement to the final vote.") },
  ];
  return (
    <section className="landing-features" aria-labelledby="landing-features">
      <div className="landing-features__layout">
        <div className="landing-features__intro">
          <Eyebrow>{t("Built for suspicion")}</Eyebrow>
          <h2 id="landing-features">{t("No two cases are the same.")}</h2>
          <p>{t("Every session is a new story. Every player holds a different piece of the truth.")}</p>
        </div>
        <ul className="landing-feature-list">
          {features.map((feature, index) => (
            <li key={feature.title}>
              <span className="landing-icon">{feature.icon}</span>
              <div>
                <h3>{feature.title}</h3>
                <p>{feature.text}</p>
              </div>
              <span className="landing-feature-list__no" dir="ltr">{String(index + 1).padStart(2, "0")}</span>
            </li>
          ))}
        </ul>
      </div>
    </section>
  );
}

function Quote() {
  return (
    <section className="landing-quote" aria-labelledby="landing-quote">
      <div className="landing-quote__art" aria-hidden="true">
        <Magnifier />
      </div>
      <div className="landing-quote__copy">
        <Eyebrow>{t("The investigation")}</Eyebrow>
        <h2 id="landing-quote">{t("The truth is never the whole story.")}</h2>
        <p>{t("Piece together statements, connect the evidence and decide who is hiding something. Every clue can change everything.")}</p>
        <blockquote>{t("“The smallest detail can expose the biggest lie.”")}</blockquote>
        <p className="landing-quote__by">{t("— Field note, case 001")}</p>
      </div>
    </section>
  );
}

function CallToAction() {
  return (
    <section className="landing-cta" aria-labelledby="landing-cta">
      <div className="landing-cta__orbit" aria-hidden="true" />
      <div className="landing-cta__orbit landing-cta__orbit--outer" aria-hidden="true" />
      <div className="landing-cta__content">
        <Eyebrow centered>{t("Your case is waiting")}</Eyebrow>
        <h2 id="landing-cta">{t("The clock is already ticking.")}</h2>
        <p>{t("Gather your people. Choose your words carefully. The next case starts with you.")}</p>
        <a className="landing-btn landing-btn--gold" href={registerUrl}>
          {t("Start a new case")}
          <ArrowUpRight />
        </a>
      </div>
    </section>
  );
}

export default function Landing() {
  return (
    <div className="landing" data-testid="home-anonymous">
      <Hero />
      <CaseStrip />
      <Steps />
      <Features />
      <Quote />
      <CallToAction />
    </div>
  );
}
