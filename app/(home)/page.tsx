import Link from 'next/link';
import { Card, Cards } from 'fumadocs-ui/components/card';
import { Clip } from '@/components/clip';

const features = [
  { title: 'Your game moves the character', href: '/docs/character/movement-modes', text: 'The animation follows and catches up. Physics and multiplayer stay in your hands.' },
  { title: 'Any speed', href: '/docs/character/speeds', text: 'The clips closest to the speed of the character are selected, and their steps are adapted to it.' },
  { title: 'Poses on top, weighted per bone', href: '/docs/modules/pose-layer', text: 'Carry, aim or swing while moving, with your own masks.' },
  { title: 'Held objects with weight', href: '/docs/modules/hands', text: 'A torch, a tool or a box trails behind on starts and turns, in one or two hands.' },
  { title: 'Heads that look', href: '/docs/modules/head-look', text: 'At a person, an object or in the direction of the aimed pose.' },
  { title: 'Bodies that react to hits', href: '/docs/modules/flinch', text: 'The body gives way where it is hit, in any pose and while moving.' },
  { title: 'Vaults and climbs', href: '/docs/modules/vaults-and-climbs', text: 'Pass the height and depth of an obstacle, and a suitable clip is fitted to it.' },
  { title: 'Jumps and falls', href: '/docs/modules/jumps-and-falls', text: 'The landing clip touches the ground when your character does.' },
  { title: 'Feet on uneven ground', href: '/docs/modules/foot-ik', text: 'On slopes and stairs, the feet stand on the ground and the hips follow.' },
  { title: 'Many characters', href: '/docs/guides/crowds', text: 'All share one database and one search, and distant ones can be updated less often.' },
  { title: 'See every decision', href: '/docs/troubleshooting/debug-view', text: 'What the player asks for, the predicted path and the selected clip, in the running game and in builds.' },
  { title: 'All modules', href: '/docs/modules', text: 'What each optional part does, and how they work together.' },
  { title: 'Open to your own modules', href: '/docs/modules/your-own-module', text: 'Change the search, the pose and the debug view from your own component.' },
];

export default function HomePage() {
  return (
    <main className="mx-auto flex w-full max-w-5xl flex-1 flex-col px-4 py-12 md:py-16">
      <h1 className="text-3xl font-semibold tracking-tight md:text-5xl">Motion matching for Unity</h1>
      <p className="mt-4 max-w-2xl text-fd-muted-foreground md:text-lg">
        Posefinder keeps choosing the recorded motion that best fits where the player wants to go. No state machine, no blend trees.
      </p>
      <p className="mt-4 max-w-2xl rounded-lg border bg-fd-card px-4 py-3 text-sm">
        <strong className="font-semibold">Posefinder comes without animations.</strong> Bring your own clips, or import those of Epic&apos;s free{' '}
        <Link href="/docs/animation-data/game-animation-sample" className="font-medium text-fd-primary underline underline-offset-4">Game Animation Sample</Link>.
      </p>
      <div className="mt-6 flex flex-wrap gap-3 text-sm font-medium">
        <Link href="/docs/getting-started/installation" className="rounded-lg bg-fd-primary px-4 py-2 text-fd-primary-foreground">
          Get started
        </Link>
        <Link href="/docs" className="rounded-lg border px-4 py-2 hover:bg-fd-accent">
          Read the docs
        </Link>
      </div>
      <Clip
        name="course"
        alt="A character runs a closed course: it vaults a low wall, steps onto a block, jumps a gap, climbs a high block, runs a curve, slides under a bar, walks sideways and backwards and crouches. Lines show the predicted path and the selected clip"
      >
        The lines belong to the debug view, which works in the running game and in builds.
      </Clip>
      <Cards className="mt-4">
        {features.map((each, index) => (
          <Card key={each.href} title={each.title} href={each.href} className={index === features.length - 1 && index % 2 === 0 ? 'col-span-full' : undefined}>
            {each.text}
          </Card>
        ))}
      </Cards>
    </main>
  );
}
