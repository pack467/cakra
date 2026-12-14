import type * as React from 'react'
import { cn } from '@/lib/utils'
import { badgeVariants, type BadgeVariantProps } from './badge-variants'

export interface BadgeProps
  extends React.HTMLAttributes<HTMLSpanElement>,
    BadgeVariantProps {}

export function Badge({ className, variant, ...props }: BadgeProps) {
  return <span data-slot="badge" className={cn(badgeVariants({ variant, className }))} {...props} />
}
